using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using AkibaQuiz.Application.Interfaces.Media;
using AkibaQuiz.Application.Services.Media;
using AkibaQuiz.Contracts.Models.Media;
using AkibaQuiz.Infrastructure.Media.Processing;

using Microsoft.Extensions.Logging;

namespace AkibaQuiz.Infrastructure.Media.Caching;

public sealed class FileSystemMediaThumbnailCache
    : IMediaThumbnailCache
{
    private const int MaxMetadataBytes =
        64 * 1024;

    private static readonly SemaphoreSlim WriteGate =
        new(1, 1);

    private static readonly JsonSerializerOptions
        JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly string _cacheRoot;

    private readonly long _maxCacheBytes;

    private readonly long _maxThumbnailBytes;

    private readonly ILogger<FileSystemMediaThumbnailCache>
        _logger;


    public FileSystemMediaThumbnailCache(
        MediaProcessingOptions options,
        ILogger<FileSystemMediaThumbnailCache> logger)
    {
        MediaProcessingOptionsValidator.Validate(
            options);

        ArgumentNullException.ThrowIfNull(logger);

        if (string.IsNullOrWhiteSpace(options.CachePath) ||
            !Path.IsPathFullyQualified(options.CachePath))
        {
            throw new ArgumentException(
                "Le chemin du cache doit être absolu.");
        }

        _cacheRoot =
            Path.GetFullPath(options.CachePath);

        _maxCacheBytes =
            options.MaxCacheBytes;

        _maxThumbnailBytes =
            options.MaxThumbnailBytes;

        _logger = logger;

        Directory.CreateDirectory(_cacheRoot);
    }

    public async Task<MediaMetadataResult?>
    TryGetMetadataAsync(
        MediaCacheKey key,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        var path = BuildCachePath(
            key,
            ".json");

        await using var stream =
            OpenReadOrNull(path);

        if (stream is null)
        {
            return null;
        }

        if (stream.Length <= 0 ||
            stream.Length > MaxMetadataBytes)
        {
            return null;
        }

        try
        {
            var bytes =
                new byte[(int)stream.Length];

            await stream.ReadExactlyAsync(
                bytes.AsMemory(),
                ct);

            var metadata =
                JsonSerializer
                    .Deserialize<MediaMetadataResult>(
                        bytes,
                        JsonOptions);

            ct.ThrowIfCancellationRequested();

            return IsMetadataValid(key, metadata)
                ? metadata
                : null;
        }
        catch (JsonException)
        {
            _logger.LogWarning(
                "MEDIA CACHE INVALID METADATA");

            return null;
        }
        catch (EndOfStreamException)
        {
            return null;
        }
    }

    public async Task StoreMetadataAsync(
    MediaCacheKey key,
    MediaMetadataResult metadata,
    CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        ArgumentNullException.ThrowIfNull(key);

        ArgumentNullException.ThrowIfNull(metadata);

        if (!IsMetadataValid(key, metadata))
        {
            throw new ArgumentException(
                "Les métadonnées ne peuvent pas être mises en cache.",
                nameof(metadata));
        }

        var bytes =
            JsonSerializer.SerializeToUtf8Bytes(
                metadata,
                JsonOptions);

        if (bytes.Length > MaxMetadataBytes)
        {
            throw new IOException(
                "Les métadonnées dépassent la taille autorisée.");
        }

        var path = BuildCachePath(
            key,
            ".json");

        using var content = new MemoryStream(
            bytes,
            writable: false);

        await WriteAtomicallyAsync(
            path,
            content,
            MaxMetadataBytes,
            isThumbnail: false,
            ct: ct);
    }

    public async Task<Stream?> TryOpenThumbnailAsync(
    MediaCacheKey key,
    CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        var path = BuildCachePath(
            key,
            ".webp");

        var stream = OpenReadOrNull(path);

        if (stream is null)
        {
            return null;
        }

        var keepStream = false;

        try
        {
            if (stream.Length <= 0 ||
                stream.Length > _maxThumbnailBytes)
            {
                return null;
            }

            if (!await HasWebpHeaderAsync(
                    stream,
                    ct))
            {
                _logger.LogWarning(
                    "MEDIA CACHE INVALID THUMBNAIL");

                return null;
            }

            ct.ThrowIfCancellationRequested();

            keepStream = true;

            return stream;
        }
        finally
        {
            if (!keepStream)
            {
                await stream.DisposeAsync();
            }
        }
    }

    public async Task StoreThumbnailAsync(
    MediaCacheKey key,
    Stream content,
    CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        ArgumentNullException.ThrowIfNull(key);

        ArgumentNullException.ThrowIfNull(content);

        if (!content.CanRead)
        {
            throw new ArgumentException(
                "Le flux doit être lisible.",
                nameof(content));
        }

        var mediaType =
            QuizMediaRules.GetMediaType(
                key.SourcePath);

        if (mediaType is not
            (QuizMediaRules.Image or
             QuizMediaRules.Video))
        {
            throw new ArgumentException(
                "Ce type de média ne possède pas de miniature.",
                nameof(key));
        }

        var path = BuildCachePath(
            key,
            ".webp");

        await WriteAtomicallyAsync(
            path,
            content,
            _maxThumbnailBytes,
            isThumbnail: true,
            ct: ct);
    }

    #region private helpers

    private long GetUsedCacheBytes(
    CancellationToken ct)
    {
        var enumerationOptions =
            new EnumerationOptions
            {
                RecurseSubdirectories = true,

                IgnoreInaccessible = false,

                AttributesToSkip =
                    FileAttributes.ReparsePoint
            };

        long usedBytes = 0;

        foreach (var path in Directory.EnumerateFiles(
                     _cacheRoot,
                     "*",
                     enumerationOptions))
        {
            ct.ThrowIfCancellationRequested();

            var length =
                new FileInfo(path).Length;

            // Eviter tout dépassement arithmétique.

            if (length >
                _maxCacheBytes - usedBytes)
            {
                return _maxCacheBytes;
            }

            usedBytes += length;
        }

        return usedBytes;
    }

    private static async Task<long> CopyBoundedAsync(
    Stream source,
    Stream destination,
    long maxBytes,
    CancellationToken ct)
    {
        var buffer = new byte[81920];

        long totalBytes = 0;

        while (true)
        {
            ct.ThrowIfCancellationRequested();

            var count = await source.ReadAsync(
                buffer.AsMemory(),
                ct);

            if (count == 0)
            {
                break;
            }

            if (count > maxBytes - totalBytes)
            {
                throw new IOException(
                    "MediaCacheCapacityExceeded");
            }

            await destination.WriteAsync(
                buffer.AsMemory(0, count),
                ct);

            totalBytes += count;
        }

        return totalBytes;
    }

    private async Task WriteAtomicallyAsync(
    string destinationPath,
    Stream content,
    long entryMaxBytes,
    bool isThumbnail,
    CancellationToken ct)
    {
        await WriteGate.WaitAsync(ct);

        try
        {
            ct.ThrowIfCancellationRequested();


            // ====================================
            // 1. CONTROLE DE CAPACITE
            // ====================================

            var usedBytes =
                GetUsedCacheBytes(ct);

            var availableBytes =
                _maxCacheBytes - usedBytes;

            if (availableBytes <= 0)
            {
                throw new IOException(
                    "MediaCacheCapacityExceeded");
            }

            var allowedBytes =
                Math.Min(
                    entryMaxBytes,
                    availableBytes);


            // ====================================
            // 2. PREPARATION DU REPERTOIRE
            // ====================================

            var directory =
                Path.GetDirectoryName(
                    destinationPath)!;

            Directory.CreateDirectory(
                directory);


            // ====================================
            // 3. FICHIER TEMPORAIRE UNIQUE
            // ====================================

            var temporaryPath =
                destinationPath +
                "." +
                Guid.NewGuid().ToString("N") +
                ".tmp";

            var temporaryCreated = false;


            try
            {
                // ================================
                // 4. ECRITURE PROGRESSIVE
                // ================================

                await using (
                    var output = new FileStream(
                        temporaryPath,
                        FileMode.CreateNew,
                        FileAccess.Write,
                        FileShare.None,
                        bufferSize: 81920,
                        options:
                            FileOptions.Asynchronous |
                            FileOptions.SequentialScan))
                {
                    temporaryCreated = true;

                    var writtenBytes =
                        await CopyBoundedAsync(
                            content,
                            output,
                            allowedBytes,
                            ct);

                    if (writtenBytes <= 0)
                    {
                        throw new IOException(
                            "MediaCacheEmptyContent");
                    }

                    await output.FlushAsync(ct);
                }


                // ================================
                // 5. VALIDATION DE LA MINIATURE
                // ================================

                if (isThumbnail)
                {
                    await using var validationStream =
                        OpenReadOrNull(
                            temporaryPath);

                    if (validationStream is null ||

                        !await HasWebpHeaderAsync(
                            validationStream,
                            ct))
                    {
                        throw new IOException(
                            "MediaCacheInvalidThumbnail");
                    }
                }


                // ================================
                // 6. CONTROLE DE L'ANNULATION
                // ================================

                ct.ThrowIfCancellationRequested();


                // ================================
                // 7. PUBLICATION
                // ================================

                File.Move(
                    temporaryPath,
                    destinationPath,
                    overwrite: true);

                temporaryCreated = false;
            }
            finally
            {
                // ================================
                // 8. NETTOYAGE
                // ================================

                if (temporaryCreated)
                {
                    try
                    {
                        File.Delete(
                            temporaryPath);
                    }
                    catch (Exception ex)
                        when (ex is IOException or
                              UnauthorizedAccessException)
                    {
                        _logger.LogWarning(
                            ex,
                            "MEDIA CACHE TEMP CLEANUP FAILED");
                    }
                }
            }
        }
        finally
        {
            WriteGate.Release();
        }
    }

    private static async Task<bool> HasWebpHeaderAsync(
    FileStream stream,
    CancellationToken ct)
    {
        if (stream.Length < 20)
        {
            return false;
        }

        var header = new byte[16];

        try
        {
            stream.Position = 0;

            await stream.ReadExactlyAsync(
                header.AsMemory(),
                ct);

            var isRiff =
                header.AsSpan(0, 4)
                    .SequenceEqual("RIFF"u8);

            var isWebp =
                header.AsSpan(8, 4)
                    .SequenceEqual("WEBP"u8);

            var hasSupportedChunk =
                header.AsSpan(12, 4)
                    .SequenceEqual("VP8 "u8) ||

                header.AsSpan(12, 4)
                    .SequenceEqual("VP8L"u8) ||

                header.AsSpan(12, 4)
                    .SequenceEqual("VP8X"u8);

            var declaredLength =
                BinaryPrimitives.ReadUInt32LittleEndian(
                    header.AsSpan(4, 4));

            return isRiff &&
                   isWebp &&
                   hasSupportedChunk &&
                   declaredLength + 8L == stream.Length;
        }
        catch (EndOfStreamException)
        {
            return false;
        }
        finally
        {
            stream.Position = 0;
        }
    }

    private static string ComputeHash(
    byte[] content)
    {
        return Convert.ToHexString(
                SHA256.HashData(content))
            .ToLowerInvariant();
    }


    private string BuildCachePath(
        MediaCacheKey key,
        string extension)
    {
        ArgumentNullException.ThrowIfNull(key);

        if (string.IsNullOrWhiteSpace(key.TenantId) ||

            key.TenantId.Any(char.IsControl) ||

            string.IsNullOrWhiteSpace(
                key.ProcessingProfile) ||

            key.SourceSizeBytes <= 0 ||

            key.SourceLastModifiedUtc == default ||

            key.SourceLastModifiedUtc.Kind
                != DateTimeKind.Utc)
        {
            throw new ArgumentException(
                "Clé de cache invalide.",
                nameof(key));
        }

        if (!MediaPathValidator.TryNormalize(
                key.SourcePath,
                out var normalizedPath) ||

            !string.Equals(
                key.SourcePath,
                normalizedPath,
                StringComparison.Ordinal))
        {
            throw new ArgumentException(
                "Chemin source invalide.",
                nameof(key));
        }


        // ========================================
        // EMPREINTE DU TENANT
        // ========================================

        var tenantHash = ComputeHash(
            Encoding.UTF8.GetBytes(
                key.TenantId));


        // ========================================
        // EMPREINTE DE L'ENTREE DE CACHE
        // ========================================

        var payload = new
        {
            SchemaVersion = 1,

            key.TenantId,

            key.SourcePath,

            key.SourceSizeBytes,

            LastModifiedTicks =
                key.SourceLastModifiedUtc.Ticks,

            key.ProcessingProfile
        };

        var mediaHash = ComputeHash(
            JsonSerializer.SerializeToUtf8Bytes(
                payload));


        // ========================================
        // CONSTRUCTION DU CHEMIN
        // ========================================

        return Path.Combine(
            _cacheRoot,
            tenantHash,
            mediaHash[..2],
            mediaHash + extension);
    }

    private static FileStream? OpenReadOrNull(
    string path)
    {
        try
        {
            return new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read | FileShare.Delete,
                bufferSize: 8192,
                options:
                    FileOptions.Asynchronous |
                    FileOptions.SequentialScan);
        }
        catch (FileNotFoundException)
        {
            return null;
        }
        catch (DirectoryNotFoundException)
        {
            return null;
        }
    }

    private static bool IsMetadataValid(
    MediaCacheKey key,
    MediaMetadataResult? metadata)
    {
        if (metadata is null ||
            !metadata.Success ||
            metadata.ErrorCode is not null ||
            metadata.SizeBytes != key.SourceSizeBytes)
        {
            return false;
        }

        var expectedType =
            QuizMediaRules.GetMediaType(
                key.SourcePath);

        if (expectedType is null ||
            metadata.TypeMediaName != expectedType)
        {
            return false;
        }

        if (expectedType is
            QuizMediaRules.Image or
            QuizMediaRules.Video)
        {
            if (metadata.Width is null or <= 0 ||
                metadata.Height is null or <= 0)
            {
                return false;
            }
        }

        return true;
    }

    #endregion
}