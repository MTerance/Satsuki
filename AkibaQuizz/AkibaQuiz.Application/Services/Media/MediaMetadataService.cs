using AkibaQuiz.Application.Interfaces.Media;
using AkibaQuiz.Contracts.Models.Media;

namespace AkibaQuiz.Application.Services.Media;

public sealed class MediaMetadataService
{
    private readonly IMediaStorageProvider _storage;

    private readonly IMediaTemporaryFileService
        _temporaryFiles;

    private readonly IMediaProcessor _processor;

    private readonly IMediaThumbnailCache _cache;

    private readonly MediaProcessingOptions _options;


    public MediaMetadataService(
        IMediaStorageProvider storage,
        IMediaTemporaryFileService temporaryFiles,
        IMediaProcessor processor,
        IMediaThumbnailCache cache,
        MediaProcessingOptions options)
    {
        _storage = storage;
        _temporaryFiles = temporaryFiles;
        _processor = processor;
        _cache = cache;
        _options = options;
    }


    public sealed record Resolution(
        MediaMetadataResult? Metadata,
        bool FromCache = false,
        string? WarningCode = null);

    private async Task<bool> IsSourceUnchangedAsync(
    MediaCacheKey expectedKey,
    CancellationToken ct)
    {
        var source = await _storage.GetFileInfoAsync(
            expectedKey.SourcePath,
            ct);

        if (source is null)
        {
            return false;
        }

        var currentKey = MediaCacheKeyFactory.TryCreate(
            expectedKey.TenantId,
            source,
            _options);

        return currentKey == expectedKey;
    }

    public async Task<Resolution> ResolveAsync(
    string tenantId,
    string path,
    bool allowProcessing,
    CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        using var timeout =
            new CancellationTokenSource(
                TimeSpan.FromSeconds(
                    allowProcessing ? 45 : 5));

        using var linked =
            CancellationTokenSource.CreateLinkedTokenSource(
                ct,
                timeout.Token);

        try
        {
            return await ResolveCoreAsync(
                tenantId,
                path,
                allowProcessing,
                linked.Token);
        }
        catch (OperationCanceledException)
            when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
            when (timeout.IsCancellationRequested)
        {
            return new Resolution(
                null,
                WarningCode: "MetadataTimeout");
        }
    }

    private async Task<Resolution> ResolveCoreAsync(
    string tenantId,
    string path,
    bool allowProcessing,
    CancellationToken ct)
    {
        // ========================================
        // 1. VALIDATION DU CHEMIN
        // ========================================

        if (!MediaPathValidator.TryNormalize(
                path,
                out var normalizedPath))
        {
            return new Resolution(null);
        }

        var mediaType =
            QuizMediaRules.GetMediaType(
                normalizedPath);

        if (mediaType is null)
        {
            return new Resolution(null);
        }


        // ========================================
        // 2. INFORMATIONS DE LA SOURCE
        // ========================================

        var source =
            await _storage.GetFileInfoAsync(
                normalizedPath,
                ct);

        if (source is null)
        {
            return new Resolution(null);
        }


        // ========================================
        // 3. CONSTRUCTION DE LA CLE
        // ========================================

        var key = MediaCacheKeyFactory.TryCreate(
            tenantId,
            source,
            _options);

        if (key is null)
        {
            return new Resolution(
                null,
                WarningCode: "CacheKeyUnavailable");
        }


        // ========================================
        // 4. PREMIERE CONSULTATION DU CACHE
        // ========================================

        var cached =
            await _cache.TryGetMetadataAsync(
                key,
                ct);

        if (cached is not null)
        {
            return new Resolution(
                cached,
                FromCache: true);
        }


        // ========================================
        // 5. MODE CONSULTATION UNIQUEMENT
        // ========================================

        if (!allowProcessing)
        {
            return new Resolution(null);
        }


        // ========================================
        // 6. COORDINATION DES TRAITEMENTS
        // ========================================

        using var lease =
            await MediaGenerationGate.AcquireAsync(
                key,
                ct);

        if (!await IsSourceUnchangedAsync(key, ct))
        {
            return new Resolution(
                null,
                WarningCode: "SourceChanged");
        }


        // ========================================
        // 7. SECONDE CONSULTATION DU CACHE
        // ========================================

        cached =
            await _cache.TryGetMetadataAsync(
                key,
                ct);

        if (cached is not null)
        {
            return new Resolution(
                cached,
                FromCache: true);
        }


        // ========================================
        // 8. EXTRACTION DES METADONNEES
        // ========================================

        return await ExtractAndStoreAsync(
            key,
            source,
            mediaType,
            ct);
    }

    private async Task<Resolution> ExtractAndStoreAsync(
    MediaCacheKey key,
    MediaStorageFileInfo source,
    string mediaType,
    CancellationToken ct)
    {
        // ========================================
        // 1. PREPARATION DU FICHIER TEMPORAIRE
        // ========================================

        await using var workspace =
            await _temporaryFiles.CreateAsync(
                key.SourcePath,
                ct);


        // ========================================
        // 2. COPIE DEPUIS ORCHARD
        // ========================================

        await using (
            var stream = await _storage.OpenReadAsync(
                key.SourcePath,
                ct))
        {
            if (stream is null)
            {
                return new Resolution(
                    null,
                    WarningCode: "FileNotFound");
            }

            var copied =
                await workspace.CopySourceAsync(
                    stream,
                    source.SizeBytes,
                    ct);

            if (!copied)
            {
                return new Resolution(
                    null,
                    WarningCode: "SourceChanged");
            }
        }


        // ========================================
        // 3. VERIFICATION DE LA SOURCE
        // ========================================

        if (!await IsSourceUnchangedAsync(key, ct))
        {
            return new Resolution(
                null,
                WarningCode: "SourceChanged");
        }


        // ========================================
        // 4. ANALYSE FFPROBE
        // ========================================

        var metadata =
            await _processor.ReadMetadataAsync(
                workspace.SourcePath,
                mediaType,
                ct);

        if (!metadata.Success)
        {
            return new Resolution(
                null,
                WarningCode:
                    metadata.ErrorCode
                    ?? "MetadataExtractionFailed");
        }


        // ========================================
        // 5. CONTROLE AVANT PUBLICATION
        // ========================================

        if (!await IsSourceUnchangedAsync(key, ct))
        {
            return new Resolution(
                null,
                WarningCode: "SourceChanged");
        }


        // ========================================
        // 6. ENREGISTREMENT DANS LE CACHE
        // ========================================

        string? warningCode = null;

        try
        {
            await _cache.StoreMetadataAsync(
                key,
                metadata,
                ct);
        }
        catch (Exception ex)
            when (ex is IOException or
                  UnauthorizedAccessException)
        {
            warningCode = "CacheWriteFailed";
        }


        // ========================================
        // 7. DERNIER CONTROLE DE VERSION
        // ========================================

        if (!await IsSourceUnchangedAsync(key, ct))
        {
            return new Resolution(
                null,
                WarningCode: "SourceChanged");
        }

        ct.ThrowIfCancellationRequested();

        return new Resolution(
            metadata,
            FromCache: false,
            WarningCode: warningCode);
    }

}