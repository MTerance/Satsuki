using AkibaQuiz.Application.Interfaces.Media;
using AkibaQuiz.Contracts.Models.Media;

namespace AkibaQuiz.Application.Services.Media;

public sealed class MediaThumbnailService
{
    private readonly IMediaStorageProvider
        _storage;

    private readonly IMediaTemporaryFileService
        _temporaryFiles;

    private readonly IMediaProcessor
        _processor;

    private readonly IMediaThumbnailCache
        _cache;

    private readonly MediaProcessingOptions
        _options;


    public MediaThumbnailService(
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

    public async Task<MediaThumbnailOpenResult> OpenAsync(
    string tenantId,
    string path,
    CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        using var timeout =
            new CancellationTokenSource(
                TimeSpan.FromMinutes(2));

        using var linked =
            CancellationTokenSource.CreateLinkedTokenSource(
                ct,
                timeout.Token);

        try
        {
            return await OpenCoreAsync(
                tenantId,
                path,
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
            return MediaThumbnailOpenResult.Failure(
                "ProcessingTimeout");
        }
    }


    #region privates methods

    private async Task<MediaThumbnailOpenResult> OpenCoreAsync(
    string tenantId,
    string path,
    CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();


        // ========================================
        // 1. VALIDATION DU CHEMIN ET DU TYPE
        // ========================================

        if (!MediaPathValidator.TryNormalize(
                path,
                out var normalizedPath))
        {
            return MediaThumbnailOpenResult.Failure(
                "InvalidPath");
        }

        var mediaType =
            QuizMediaRules.GetMediaType(
                normalizedPath);

        if (mediaType is not
            (QuizMediaRules.Image or
             QuizMediaRules.Video))
        {
            return MediaThumbnailOpenResult.Failure(
                "InvalidMediaType");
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
            return MediaThumbnailOpenResult.Failure(
                "FileNotFound");
        }

        if (source.SizeBytes <= 0)
        {
            return MediaThumbnailOpenResult.Failure(
                "InvalidMedia");
        }

        if (source.SizeBytes > _options.MaxSourceBytes)
        {
            return MediaThumbnailOpenResult.Failure(
                "SourceTooLarge");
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
            return MediaThumbnailOpenResult.Failure(
                "CacheKeyUnavailable");
        }


        // ========================================
        // 4. PREMIERE CONSULTATION DU CACHE
        // ========================================

        var cached =
            await _cache.TryOpenThumbnailAsync(
                key,
                ct);

        if (cached is not null)
        {
            return new MediaThumbnailOpenResult(
                cached,
                null,
                FromCache: true);
        }


        // ========================================
        // 5. VERROU DE GENERATION
        // ========================================

        using var generationLease =
            await MediaGenerationGate.AcquireAsync(
                key,
                ct);


        // ========================================
        // 6. VERIFICATION DE LA VERSION
        // ========================================

        if (!await IsSourceUnchangedAsync(
                key,
                ct))
        {
            return MediaThumbnailOpenResult.Failure(
                "SourceChanged");
        }


        // ========================================
        // 7. SECONDE CONSULTATION DU CACHE
        // ========================================

        cached =
            await _cache.TryOpenThumbnailAsync(
                key,
                ct);

        if (cached is not null)
        {
            return new MediaThumbnailOpenResult(
                cached,
                null,
                FromCache: true);
        }


        // ========================================
        // 8. GENERATION ET PUBLICATION
        // ========================================

        return await GenerateAndStoreAsync(
            key,
            source,
            mediaType,
            ct);
    }

    private async Task<MediaThumbnailOpenResult>
    GenerateAndStoreAsync(
        MediaCacheKey key,
        MediaStorageFileInfo source,
        string mediaType,
        CancellationToken ct)
    {
        // ========================================
        // 1. PREPARATION DU REPERTOIRE
        // ========================================

        await using var workspace =
            await _temporaryFiles.CreateAsync(
                key.SourcePath,
                ct);


        // ========================================
        // 2. LECTURE DE LA SOURCE ORCHARD
        // ========================================

        await using (
            var sourceStream =
                await _storage.OpenReadAsync(
                    key.SourcePath,
                    ct))
        {
            if (sourceStream is null)
            {
                return MediaThumbnailOpenResult.Failure(
                    "FileNotFound");
            }

            var copied =
                await workspace.CopySourceAsync(
                    sourceStream,
                    source.SizeBytes,
                    ct);

            if (!copied)
            {
                return MediaThumbnailOpenResult.Failure(
                    "SourceChanged");
            }
        }


        // ========================================
        // 3. CONTROLE APRES LA COPIE
        // ========================================

        if (!await IsSourceUnchangedAsync(
                key,
                ct))
        {
            return MediaThumbnailOpenResult.Failure(
                "SourceChanged");
        }


        // ========================================
        // 4. GENERATION DU WEBP
        // ========================================

        var result =
            await _processor.GenerateThumbnailAsync(
                workspace.SourcePath,
                workspace.ThumbnailPath,
                mediaType,
                positionSeconds: null,
                ct: ct);

        if (!result.Success)
        {
            return MediaThumbnailOpenResult.Failure(
                result.ErrorCode
                ?? "ThumbnailGenerationFailed");
        }


        // ========================================
        // 5. CONTROLE AVANT PUBLICATION
        // ========================================

        if (!await IsSourceUnchangedAsync(
                key,
                ct))
        {
            return MediaThumbnailOpenResult.Failure(
                "SourceChanged");
        }


        // ========================================
        // 6. PUBLICATION DANS LE CACHE
        // ========================================

        await using (
            var thumbnail =
                workspace.OpenThumbnailRead())
        {
            await _cache.StoreThumbnailAsync(
                key,
                thumbnail,
                ct);
        }


        // ========================================
        // 7. DERNIER CONTROLE DE VERSION
        // ========================================

        if (!await IsSourceUnchangedAsync(
                key,
                ct))
        {
            return MediaThumbnailOpenResult.Failure(
                "SourceChanged");
        }


        // ========================================
        // 8. OUVERTURE DE LA MINIATURE PERSISTANTE
        // ========================================

        var cached =
            await _cache.TryOpenThumbnailAsync(
                key,
                ct);

        if (cached is null)
        {
            return MediaThumbnailOpenResult.Failure(
                "CacheReadFailed");
        }

        return new MediaThumbnailOpenResult(
            cached,
            null,
            FromCache: false);
    }

    private async Task<bool> IsSourceUnchangedAsync(
    MediaCacheKey expectedKey,
    CancellationToken ct)
    {
        var currentSource =
            await _storage.GetFileInfoAsync(
                expectedKey.SourcePath,
                ct);

        if (currentSource is null)
        {
            return false;
        }

        var currentKey =
            MediaCacheKeyFactory.TryCreate(
                expectedKey.TenantId,
                currentSource,
                _options);

        return currentKey == expectedKey;
    }

    #endregion

}