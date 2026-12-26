using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using AkibaQuiz.Contracts;
using AkibaQuiz.Contracts.Models.Stages;

namespace AkibaQuiz.Application.Validation;

public static class StagePackageReader
{
    public const int MaxManifestBytes = 64 * 1024;
    public const int MaxPngBytes = 16 * 1024 * 1024;
    public const int MaxArchiveBytes = 22 * 1024 * 1024;
    public const int MaxRequestBytes = 23 * 1024 * 1024;
    public const int MaxDimension = 4096;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        MaxDepth = 16
    };

    private static ApiValidationException Invalid(string message) => new(message);

    public static string Serialize(StageManifest manifest) => JsonSerializer.Serialize(manifest, JsonOptions);
    public static StageManifest Deserialize(string json)
        => JsonSerializer.Deserialize<StageManifest>(json, JsonOptions)
            ?? throw Invalid("Manifeste absent.");

    public static void ValidatePage(int page, int pageSize)
    {
        if (page < 1 || pageSize is < 1 or > 100)
            throw Invalid("Pagination invalide (page >= 1, pageSize de 1 à 100).");
    }

    private static async Task<byte[]> ReadBoundedAsync(Stream stream, int max, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[64 * 1024];
        int n;
        while ((n = await stream.ReadAsync(chunk.AsMemory(), ct)) != 0)
        {
            if (buffer.Length + n > max) throw Invalid("Taille du fichier supérieure à la limite autorisée.");
            buffer.Write(chunk, 0, n);
        }
        return buffer.ToArray();
    }

    private static async Task<byte[]> ReadEntryAsync(ZipArchiveEntry entry, int max, CancellationToken ct)
    {
        if (entry.Length <= 0 || entry.Length > max) throw Invalid("Taille d'entrée ZIP invalide.");
        await using var stream = entry.Open();
        var result = await ReadBoundedAsync(stream, max, ct);
        if (result.LongLength != entry.Length) throw Invalid("Longueur d'entrée ZIP incohérente.");
        return result;
    }

    // Exact F1 pair or F2.3 triple, at root or inside one top-level directory.
    // No extraction to disk and no user-controlled destination paths.
    public static async Task<StagePackage> ReadAsync(Stream input, CancellationToken ct)
    {
        try
        {
            var archiveBytes = await ReadBoundedAsync(input, MaxArchiveBytes, ct);
            using var mem = new MemoryStream(archiveBytes, writable: false);
            using var zip = new ZipArchive(mem, ZipArchiveMode.Read);
            if (zip.Entries.Count is < 2 or > 4) throw Invalid("Le ZIP doit contenir stage.json, stage.png et éventuellement stage-surfaces.json.");
            ZipArchiveEntry? jsonEntry = null, pngEntry = null, geometryEntry = null;
            string? prefix = null, directory = null;
            foreach (var entry in zip.Entries)
            {
                ct.ThrowIfCancellationRequested();
                var path = entry.FullName;
                if (path.Length > 512 || path.Any(char.IsControl) || path.Contains('\\') || path.Contains(':'))
                    throw Invalid("Chemin ZIP invalide.");
                var parts = path.Split('/');
                if (parts.Length is < 1 or > 2 || parts[0] is "" or "." or "..")
                    throw Invalid("Chemin ZIP invalide.");
                if (parts.Length == 2 && parts[1] == "")
                {
                    if (directory is not null || entry.Length != 0) throw Invalid("Répertoire ZIP invalide.");
                    directory = parts[0] + "/";
                    continue;
                }
                var entryPrefix = parts.Length == 2 ? parts[0] + "/" : "";
                prefix ??= entryPrefix;
                if (prefix != entryPrefix) throw Invalid("Tous les fichiers doivent se trouver dans le même répertoire.");
                switch (parts[^1])
                {
                    case "stage.json" when jsonEntry is null: jsonEntry = entry; break;
                    case "stage.png" when pngEntry is null: pngEntry = entry; break;
                    case "stage-surfaces.json" when geometryEntry is null: geometryEntry = entry; break;
                    default: throw Invalid("Fichier ZIP inattendu ou dupliqué.");
                }
            }
            if (jsonEntry is null || pngEntry is null || (directory is not null && directory != prefix))
                throw Invalid("ZIP SSS incomplet.");
            var jsonBytes = await ReadEntryAsync(jsonEntry, MaxManifestBytes, ct);
            var png = await ReadEntryAsync(pngEntry, MaxPngBytes, ct);
            var json = new UTF8Encoding(false, true).GetString(jsonBytes);
            if (json.StartsWith('\uFEFF')) json = json[1..];
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 16 });
            RejectDuplicateProperties(doc.RootElement);
            var manifest = ValidateManifest(Deserialize(json), png, ct);

            // Export time is transport metadata. Re-exporting the same capture at a later time
            // must not create another version. Every other normalized field participates.
            var semantic = Serialize(manifest with { ExportedAtUtc = DateTimeOffset.UnixEpoch });
            var digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(semantic))).ToLowerInvariant();
            StageGeometryPackage? geometry = null;
            if (geometryEntry is not null)
            {
                var bytes=await ReadEntryAsync(geometryEntry,StageGeometryReader.MaxManifestBytes,ct);
                var geometryJson=new UTF8Encoding(false,true).GetString(bytes);
                if (geometryJson.StartsWith('\uFEFF')) geometryJson=geometryJson[1..];
                geometry=StageGeometryReader.Read(geometryJson,manifest,ct);
            }
            return new StagePackage(manifest, Serialize(manifest), digest, png) { Geometry=geometry };
        }
        catch (Exception ex) when (ex is InvalidDataException or JsonException or DecoderFallbackException
            or EndOfStreamException or NotSupportedException)
        {
            throw Invalid("Archive, manifeste JSON ou image PNG non conforme.");
        }
    }

    private static void RejectDuplicateProperties(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var p in element.EnumerateObject())
            {
                if (!names.Add(p.Name)) throw Invalid("Propriété JSON dupliquée.");
                RejectDuplicateProperties(p.Value);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
            foreach (var child in element.EnumerateArray()) RejectDuplicateProperties(child);
    }

    private static bool IsHex256(string? s) => s is { Length: 64 } && s.All(Uri.IsHexDigit);
    private static bool IsText(string? s, int max) => !string.IsNullOrWhiteSpace(s)
        && s.Length <= max && s == s.Trim() && !s.Any(char.IsControl);

    private static StageManifest ValidateManifest(StageManifest m, byte[] png, CancellationToken ct)
    {
        if (m.SchemaVersion != 1) throw Invalid("Version de manifeste SSS non supportée.");
        if (!IsText(m.StageId, 128) || !m.StageId.StartsWith("uid://", StringComparison.Ordinal)
            || m.StageId.Length <= 6 || !m.StageId[6..].All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9'))
            throw Invalid("Identifiant Godot uid:// invalide.");
        if (!IsText(m.Name, 200)) throw Invalid("Nom du décor invalide.");
        if (!IsText(m.ScenePath, 512) || !m.ScenePath.StartsWith("res://", StringComparison.Ordinal)
            || m.ScenePath.Contains('\\') || !(m.ScenePath.EndsWith(".tscn", StringComparison.Ordinal)
            || m.ScenePath.EndsWith(".scn", StringComparison.Ordinal))
            || m.ScenePath[6..].Split('/').Any(s => s is "" or "." or ".." || s.Contains(':')))
            throw Invalid("Chemin de scène Godot invalide.");
        if (!IsHex256(m.CaptureRevision) || m.ExportedAtUtc.Offset != TimeSpan.Zero
            || m.ExportedAtUtc < DateTimeOffset.UnixEpoch)
            throw Invalid("Révision de capture ou date UTC invalide.");
        var map = m.Map;
        if (map is null || map.ImageFile != "stage.png" || map.Projection != "orthographic" ||
            map.ImageXAxis != "+X" || map.ImageYAxis != "+Z" || !IsHex256(map.ImageSha256))
            throw Invalid("Projection orthographique +X/+Z ou référence PNG invalide.");
        if (map.WidthPx is < 1 or > MaxDimension || map.HeightPx is < 1 or > MaxDimension)
            throw Invalid("Dimensions PNG hors limites.");
        var b = map.Bounds;
        var y = map.GeometryHeightRange;
        if (b is null || y is null || !new[] { b.MinX,b.MaxX,b.MinZ,b.MaxZ,y.MinY,y.MaxY }.All(v => double.IsFinite(v))
            || b.MaxX <= b.MinX || b.MaxZ <= b.MinZ || y.MaxY < y.MinY)
            throw Invalid("Bornes spatiales invalides.");
        var ratio = (b.MaxX - b.MinX) / (b.MaxZ - b.MinZ);
        var imageRatio = (double)map.WidthPx / map.HeightPx;
        if (!double.IsFinite(ratio) || ratio <= 0 || Math.Abs(ratio / imageRatio - 1) > 0.01)
            throw Invalid("Rapport largeur/hauteur incohérent avec les bornes (tolérance 1 %).");
        var sha = Convert.ToHexString(SHA256.HashData(png)).ToLowerInvariant();
        if (!sha.Equals(map.ImageSha256, StringComparison.OrdinalIgnoreCase))
            throw Invalid("SHA-256 du PNG différent du manifeste.");
        ValidatePng(png, map.WidthPx, map.HeightPx, ct);
        return m with { CaptureRevision = m.CaptureRevision.ToLowerInvariant(),
            Map = map with { ImageSha256 = sha } };
    }

    // MVP v1: PNG Godot truecolor RGB/RGBA, 8 bits, non-interlaced.
    // Check chunk boundaries, CRC, supported chunks and exact inflated scanline length.
    public static void ValidatePng(byte[] bytes, int expectedWidth, int expectedHeight, CancellationToken ct)
    {
        ReadOnlySpan<byte> signature = [137,80,78,71,13,10,26,10];
        if (bytes.Length < 33 || bytes.Length > MaxPngBytes || !bytes.AsSpan(0,8).SequenceEqual(signature))
            throw Invalid("Signature PNG invalide.");
        using var idat = new MemoryStream();
        var pos = 8;
        var channels = 0;
        var seenIdat = false;
        var ended = false;
        var ancillary = new HashSet<string>(StringComparer.Ordinal);
        while (pos < bytes.Length)
        {
            ct.ThrowIfCancellationRequested();
            if (bytes.Length - pos < 12) throw Invalid("Bloc PNG tronqué.");
            var size = BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(pos,4));
            if (size > (uint)(bytes.Length - pos - 12)) throw Invalid("Taille de bloc PNG invalide.");
            var length = (int)size;
            var type = Encoding.ASCII.GetString(bytes, pos+4, 4);
            var data = bytes.AsSpan(pos+8, length);
            var crc = BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(pos+8+length,4));
            if (Crc32(bytes.AsSpan(pos+4, length+4)) != crc) throw Invalid("CRC PNG invalide.");
            if (pos == 8 && type != "IHDR") throw Invalid("IHDR PNG absent.");
            switch (type)
            {
                case "IHDR" when pos == 8 && length == 13:
                    var width = BinaryPrimitives.ReadUInt32BigEndian(data[..4]);
                    var height = BinaryPrimitives.ReadUInt32BigEndian(data.Slice(4,4));
                    if (width != expectedWidth || height != expectedHeight ||
                        width is < 1 or > MaxDimension || height is < 1 or > MaxDimension
                        || data[8] != 8 || data[9] is not (2 or 6) || data[10] != 0 || data[11] != 0 || data[12] != 0)
                        throw Invalid("IHDR PNG différent du manifeste ou format non supporté.");
                    channels = data[9] == 6 ? 4 : 3;
                    break;
                case "IDAT" when channels > 0:
                    seenIdat = true;
                    idat.Write(data);
                    break;
                case "IEND" when length == 0 && seenIdat:
                    ended = true;
                    break;
                case "sRGB" when !seenIdat && length == 1 && data[0] <= 3 && ancillary.Add(type):
                case "gAMA" when !seenIdat && length == 4 && ancillary.Add(type):
                case "cHRM" when !seenIdat && length == 32 && ancillary.Add(type):
                case "pHYs" when !seenIdat && length == 9 && data[8] <= 1 && ancillary.Add(type):
                    break;
                default: throw Invalid("Bloc PNG inattendu ou format hors contrat Godot v1.");
            }
            pos += length + 12;
            if (ended) break;
        }
        if (!ended || pos != bytes.Length || idat.Length == 0)
            throw Invalid("PNG incomplet ou données après IEND.");
        idat.Position = 0;
        using var zlib = new ZLibStream(idat, CompressionMode.Decompress);
        var row = new byte[1 + expectedWidth * channels];
        for (var y = 0; y < expectedHeight; y++)
        {
            ct.ThrowIfCancellationRequested();
            zlib.ReadExactly(row);
            if (row[0] > 4) throw Invalid("Filtre de ligne PNG invalide.");
        }
        if (zlib.ReadByte() != -1) throw Invalid("Taille décompressée PNG excessive.");
    }

    private static readonly uint[] CrcTable = Enumerable.Range(0,256).Select(i =>
    {
        var c = (uint)i;
        for (var j=0; j<8; j++) c = (c & 1) != 0 ? 0xedb88320u ^ (c >> 1) : c >> 1;
        return c;
    }).ToArray();

    private static uint Crc32(ReadOnlySpan<byte> data)
    {
        uint crc = 0xffffffffu;
        foreach (var b in data) crc = CrcTable[(int)((crc ^ b) & 255)] ^ (crc >> 8);
        return crc ^ 0xffffffffu;
    }
}
