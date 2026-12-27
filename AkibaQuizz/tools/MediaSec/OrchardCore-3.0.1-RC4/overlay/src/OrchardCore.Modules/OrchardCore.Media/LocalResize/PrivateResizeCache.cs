using System.Security.Cryptography;
using System.Text.Json;
using OrchardCore.Media.Processing;

namespace OrchardCore.Media.LocalResize;

// Tenant-only cache. No URL mapping, no original media writes and no recursive deletion.
internal sealed class PrivateResizeCache : IDisposable
{
    internal const int MaxEntries = 512;
    internal const long MaxBytes = 128L * 1024 * 1024;
    private const string Folder = "aqs-resize-cache-v2";
    private readonly string _root;
    private readonly SemaphoreSlim _gate = new(1, 1);

    private PrivateResizeCache(string root) => _root = root;

    internal static PrivateResizeCache Create(string tenantRoot, string assetsPath, string webRoot)
    {
        if (string.IsNullOrWhiteSpace(tenantRoot) || string.IsNullOrWhiteSpace(assetsPath))
        {
            throw new InvalidOperationException("Tenant/media root is not configured.");
        }
        var root = Path.GetFullPath(Path.Combine(tenantRoot, Folder));
        var media = Path.GetFullPath(Path.Combine(tenantRoot, assetsPath));
        if (Overlap(media, root) || (!string.IsNullOrEmpty(webRoot) && Overlap(Path.GetFullPath(webRoot), root)))
        {
            throw new InvalidOperationException("Resize cache overlaps the media or web root.");
        }
        return new PrivateResizeCache(root);
    }

    private static bool Overlap(string a, string b) => Within(a, b) || Within(b, a);

    internal static bool Within(string parent, string child)
    {
        var relative = Path.GetRelativePath(parent, child);
        return !Path.IsPathRooted(relative) && relative != ".."
            && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            && !relative.StartsWith(".." + Path.AltDirectorySeparatorChar, StringComparison.Ordinal);
    }

    internal static string Key(string relativePath, byte[] source, ImageProcessingCommands commands)
    {
        var payload = JsonSerializer.SerializeToUtf8Bytes(new
        {
            Version = "aqs-netvips-3.2.0-native-8.18.8-v2",
            Path = relativePath,
            Source = Convert.ToHexString(SHA256.HashData(source)),
            Commands = commands,
        });
        return Convert.ToHexStringLower(SHA256.HashData(payload));
    }

    internal async Task<byte[]> TryReadAsync(string key, int maxDays, CancellationToken ct)
    {
        if (maxDays <= 0) { return null; }
        ValidateKey(key);
        await _gate.WaitAsync(ct);
        try
        {
            if (!Ready(false)) { return null; }
            var file = new FileInfo(Path.Combine(_root, key + ".bin"));
            if (!file.Exists || (file.Attributes & FileAttributes.ReparsePoint) != 0 ||
                file.LastWriteTimeUtc < Cutoff(maxDays) || file.Length <= 0 ||
                file.Length > AkibaQuiz.MediaSec2.BoundedImageProcessingEngine.MaxEncodedBytes)
            {
                return null;
            }
            await using var input = file.OpenRead();
            return await ReadBoundedAsync(input, ct);
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
        finally { _gate.Release(); }
    }

    internal async Task TryWriteAsync(string key, byte[] bytes, int maxDays, CancellationToken ct)
    {
        if (maxDays <= 0 || bytes.Length == 0 || bytes.Length > AkibaQuiz.MediaSec2.BoundedImageProcessingEngine.MaxEncodedBytes) { return; }
        ValidateKey(key);
        await _gate.WaitAsync(ct);
        string temporary = null;
        try
        {
            if (!Ready(true)) { return; }
            Purge(Cutoff(maxDays), bytes.Length, 1);
            // Do not write if quota could not be freed, including locked files.
            var entries = Entries().ToArray();
            if (entries.Length >= MaxEntries || entries.Sum(x => x.Length) > MaxBytes - bytes.Length) { return; }
            var target = Path.Combine(_root, key + ".bin");
            if (File.Exists(target) && (File.GetAttributes(target) & FileAttributes.ReparsePoint) != 0) { return; }
            temporary = Path.Combine(_root, key + "." + Guid.NewGuid().ToString("N") + ".tmp");
            await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, true))
            {
                await stream.WriteAsync(bytes, ct);
            }
            File.Move(temporary, target, true);
            temporary = null;
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        finally
        {
            if (temporary != null) { TryDelete(temporary); }
            _gate.Release();
        }
    }

    internal async Task CleanAsync(int maxDays, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            if (Ready(false)) { Purge(Cutoff(maxDays), 0, 0); }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        finally { _gate.Release(); }
    }

    private bool Ready(bool create)
    {
        // The configured tenant root is trusted; don't follow a substituted cache directory.
        var parent = Path.GetDirectoryName(_root);
        if (!Directory.Exists(parent)) { return false; }
        if ((File.GetAttributes(parent) & FileAttributes.ReparsePoint) != 0) { return false; }
        if (!Directory.Exists(_root))
        {
            if (!create) { return false; }
            Directory.CreateDirectory(_root);
        }
        return (File.GetAttributes(_root) & FileAttributes.ReparsePoint) == 0;
    }

    private static DateTime Cutoff(int days) => days <= 0 ? DateTime.MaxValue : DateTime.UtcNow.AddDays(-Math.Clamp(days, 0, 3650));

    private IEnumerable<FileInfo> Entries()
        => new DirectoryInfo(_root).EnumerateFiles("*.bin", SearchOption.TopDirectoryOnly)
            .Where(x => ValidKey(Path.GetFileNameWithoutExtension(x.Name)) &&
                (x.Attributes & FileAttributes.ReparsePoint) == 0);

    private void Purge(DateTime cutoff, int incomingBytes, int incomingEntries)
    {
        foreach (var file in new DirectoryInfo(_root).EnumerateFiles("*.tmp", SearchOption.TopDirectoryOnly))
        {
            var fields = file.Name.Split('.');
            if (fields.Length == 3 && ValidKey(fields[0]) && Guid.TryParseExact(fields[1], "N", out _) &&
                (file.Attributes & FileAttributes.ReparsePoint) == 0 && file.LastWriteTimeUtc < DateTime.UtcNow.AddDays(-1))
            {
                TryDelete(file.FullName);
            }
        }
        var files = Entries().OrderBy(x => x.LastWriteTimeUtc).ToArray();
        long total = files.Sum(x => x.Length);
        int count = files.Length;
        foreach (var file in files)
        {
            if (file.LastWriteTimeUtc >= cutoff && total <= MaxBytes - incomingBytes && count <= MaxEntries - incomingEntries)
            {
                continue;
            }
            var length = file.Length;
            if (TryDelete(file.FullName)) { total -= length; count--; }
        }
    }

    private static bool TryDelete(string path)
    {
        try { File.Delete(path); return true; }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    private static bool ValidKey(string key) => key.Length == 64 && key.All(x => x is >= '0' and <= '9' or >= 'a' and <= 'f');
    private static void ValidateKey(string key)
    {
        if (!ValidKey(key)) { throw new ArgumentException("Invalid cache digest.", nameof(key)); }
    }

    internal static async Task<byte[]> ReadBoundedAsync(Stream input, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[65536];
        while (true)
        {
            var n = await input.ReadAsync(chunk.AsMemory(), ct);
            if (n == 0) { return buffer.ToArray(); }
            if (buffer.Length + n > AkibaQuiz.MediaSec2.BoundedImageProcessingEngine.MaxEncodedBytes)
            {
                throw new InvalidDataException("Encoded input exceeds resize limit.");
            }
            await buffer.WriteAsync(chunk.AsMemory(0, n), ct);
        }
    }

    public void Dispose() => _gate.Dispose();
}
