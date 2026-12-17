using AkibaQuiz.Api.Security;
using AkibaQuiz.Application.Interfaces.Media;
using AkibaQuiz.Application.Services.Media;
using AkibaQuiz.Contracts.Models.Media;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using OrchardCore.Environment.Shell;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OrchardCore.Admin;
using OrchardCore.Media;
using Microsoft.Extensions.DependencyInjection;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace AkibaQuiz.Api.Controllers;

[Authorize]
public sealed class MediaPreviewController : Controller
{
    private readonly IMediaPreviewService
        _previewService;

    private readonly IAuthorizationService
        _authorizationService;

    private readonly IShellFeaturesManager
    _shellFeaturesManager;

    public MediaPreviewController(
        IMediaPreviewService previewService,
        IAuthorizationService authorizationService,
        IShellFeaturesManager shellFeaturesManager)
    {
        _shellFeaturesManager = shellFeaturesManager;
        _previewService = previewService;

        _authorizationService =
            authorizationService;
    }

    [HttpGet]
    [Admin("AkibaQuizz/Media/Thumbnail")]
    [ResponseCache(
    NoStore = true,
    Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Thumbnail(
    [FromQuery] string? path,
    [FromServices] MediaThumbnailService thumbnailService,
    [FromServices] ShellSettings shellSettings,
    [FromServices] IAuthorizationService authorization,
    [FromServices] IShellFeaturesManager shellFeaturesManager,
    [FromServices] ILogger<MediaPreviewController> logger,
    CancellationToken ct)
    {
        Response.Headers["X-Content-Type-Options"] =
            "nosniff";


        // ========================================
        // 1. AUTORISATIONS GENERALES
        // ========================================

        if (!await authorization.AuthorizeAsync(
                User,
                QuizPermissions.ManageQuizQuestions))
        {
            return Forbid();
        }

        if (!await authorization.AuthorizeAsync(
                User,
                MediaPermissions.ManageMedia))
        {
            return Forbid();
        }


        // ========================================
        // 2. VALIDATION DU CHEMIN
        // ========================================

        if (!MediaPathValidator.TryNormalize(
                path,
                out var normalizedPath))
        {
            return BadRequest(new
            {
                errorCode = "InvalidPath"
            });
        }


        // ========================================
        // 3. AUTORISATION SUR LE DOSSIER
        // ========================================

        if (!await authorization.AuthorizeAsync(
                User,
                MediaPermissions.ManageMediaFolder,
                (object)normalizedPath))
        {
            return Forbid();
        }


        // ========================================
        // 4. SECURE MEDIA
        // ========================================

        var enabledFeatures =
            await shellFeaturesManager
                .GetEnabledFeaturesAsync();

        var secureMediaEnabled =
            enabledFeatures.Any(
                feature =>
                    feature.Id ==
                    "OrchardCore.Media.Security");

        if (secureMediaEnabled &&
            !await authorization.AuthorizeAsync(
                User,
                MediaPermissions.ViewMedia,
                (object)normalizedPath))
        {
            return Forbid();
        }


        // ========================================
        // 5. ACTIVATION CONTROLEE DU MOTEUR
        // ========================================

        var processingEnabled =
            IsMediaProcessingEnabled();

        if (!processingEnabled)
        {
            return StatusCode(503, new
            {
                errorCode = "MediaProcessingDisabled"
            });
        }


        // ========================================
        // 6. VALIDATION DU TYPE
        // ========================================

        var mediaType =
            QuizMediaRules.GetMediaType(
                normalizedPath);

        if (mediaType is not
            (QuizMediaRules.Image or
             QuizMediaRules.Video))
        {
            return BadRequest(new
            {
                errorCode = "InvalidMediaType"
            });
        }


        // ========================================
        // 7. OUVERTURE DE LA MINIATURE
        // ========================================

        try
        {
            var result =
                await thumbnailService.OpenAsync(
                    shellSettings.Name,
                    normalizedPath,
                    ct);

            if (!result.Success ||
                result.Content is null)
            {
                var statusCode = result.ErrorCode switch
                {
                    "FileNotFound" => 404,

                    "InvalidPath" or
                    "InvalidMediaType" => 400,

                    "SourceChanged" => 409,

                    "SourceTooLarge" or
                    "ImageTooLarge" or
                    "VideoFrameTooLarge" => 413,

                    "InvalidMedia" or
                    "UnsupportedFormat" or
                    "CacheKeyUnavailable" or
                    "MetadataExtractionFailed" or
                    "ThumbnailGenerationFailed" or
                    "InvalidProcessorOutput" or
                    "ThumbnailTooLarge" => 422,

                    _ => 503
                };

                logger.LogWarning(
                    "MEDIA THUMBNAIL FAILED Code={Code}",
                    result.ErrorCode);

                return StatusCode(statusCode, new
                {
                    errorCode =
                        result.ErrorCode
                        ?? "ThumbnailUnavailable"
                });
            }


            // ====================================
            // 8. REPONSE BINAIRE
            // ====================================

            Response.Headers["X-Akiba-Media-Cache"] =
                result.FromCache
                    ? "HIT"
                    : "MISS";

            return File(
                result.Content,
                "image/webp");
        }
        catch (OperationCanceledException)
            when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(
                ex,
                "MEDIA THUMBNAIL PROCESSING FAILED");

            return StatusCode(503, new
            {
                errorCode = "ThumbnailUnavailable"
            });
        }
    }


    [Admin("AkibaQuizz/Media/Preview")]
    [HttpGet]
    [ResponseCache(
        NoStore = true,
        Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Preview(
        [FromQuery] string? path,
        CancellationToken ct, [FromQuery] bool includeMetadata = false)
    {
        // ========================================
        // 1. PERMISSION METIER
        // ========================================

        if (!await _authorizationService.AuthorizeAsync(
                User,
                QuizPermissions.ManageQuizQuestions))
        {
            return Forbid();
        }


        // ========================================
        // 2. PERMISSION ORCHARD
        // ========================================

        if (!await _authorizationService.AuthorizeAsync(
                User,
                MediaPermissions.ManageMedia))
        {
            return Forbid();
        }


        // ========================================
        // 3. VALIDATION DU CHEMIN
        // ========================================

        if (!MediaPathValidator.TryNormalize(
                path,
                out var normalizedPath))
        {
            return BadRequest(new
            {
                errorCode = "InvalidPath",

                error =
                    "Chemin média Orchard invalide."
            });
        }


        // ========================================
        // 4. PERMISSION SUR LE DOSSIER
        // ========================================

        if (!await _authorizationService.AuthorizeAsync(
                User,
                MediaPermissions.ManageMediaFolder,
                (object)normalizedPath))
        {
            return Forbid();
        }


        // ========================================
        // 5. SECURE MEDIA
        // ========================================

        var enabledFeatures = await _shellFeaturesManager
            .GetEnabledFeaturesAsync();

        var secureMediaEnabled = enabledFeatures.Any(
            feature => feature.Id == "OrchardCore.Media.Security");

        if (secureMediaEnabled &&
            !await _authorizationService.AuthorizeAsync(
                User,
                MediaPermissions.ViewMedia,
                (object)normalizedPath))
        {
            return Forbid();
        }


        // ========================================
        // 6. VALIDATION DU FORMAT
        // ========================================

        if (QuizMediaRules.GetMediaType(
                normalizedPath) is null)
        {
            return BadRequest(new
            {
                errorCode = "UnsupportedFormat",

                error =
                    "Format média non pris en charge."
            });
        }


        // ========================================
        // 7. EXECUTION DU CAS D'UTILISATION
        // ========================================

        var result = await _previewService
            .ResolveAsync(normalizedPath, ct);

        var enrichedResult =
    await EnrichPreviewAsync(
        result,
        allowProcessing: includeMetadata,
        ct: ct);

        return Json(enrichedResult); ;
    }

    // ========================================
    // BATCH MEDIA PREVIEW
    // Prévisualisation des médias
    // ========================================

    [Admin("AkibaQuizz/Media/PreviewBatch")]
    [HttpPost]
    [ValidateAntiForgeryToken]
    [ResponseCache(
        NoStore = true,
        Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> PreviewBatch(
        [FromForm] List<string>? paths,
        CancellationToken ct)
    {
        // ========================================
        // 1. PERMISSIONS GENERALES
        // ========================================

        if (!await _authorizationService.AuthorizeAsync(
                User,
                QuizPermissions.ManageQuizQuestions))
        {
            return Forbid();
        }

        if (!await _authorizationService.AuthorizeAsync(
                User,
                MediaPermissions.ManageMedia))
        {
            return Forbid();
        }


        // ========================================
        // 2. VALIDATION DE LA REQUETE
        // ========================================

        if (!ModelState.IsValid)
        {
            return BadRequest(new
            {
                errorCode = "InvalidRequest",
                error = "Requête invalide."
            });
        }

        if (paths is null ||
            paths.Count == 0 ||
            paths.Count > QuizMediaRules.MaxAssociations)
        {
            return BadRequest(new
            {
                errorCode = "InvalidBatchSize",

                error =
                    $"Le nombre de médias doit être compris " +
                    $"entre 1 et {QuizMediaRules.MaxAssociations}."
            });
        }

        var requestedCount = paths.Count;


        // ========================================
        // 3. NORMALISATION ET DEDUPLICATION
        // ========================================

        var uniquePaths = new List<string>(
            requestedCount);

        var seen = new HashSet<string>(
            StringComparer.Ordinal);

        foreach (var path in paths)
        {
            ct.ThrowIfCancellationRequested();

            if (!MediaPathValidator.TryNormalize(
                    path,
                    out var normalizedPath))
            {
                return BadRequest(new
                {
                    errorCode = "InvalidPath",

                    error =
                        "Chemin média Orchard invalide."
                });
            }

            if (QuizMediaRules.GetMediaType(
                    normalizedPath) is null)
            {
                return BadRequest(new
                {
                    errorCode = "UnsupportedFormat",

                    error =
                        "Format média non pris en charge."
                });
            }

            if (seen.Add(normalizedPath))
            {
                uniquePaths.Add(normalizedPath);
            }
        }


        // ========================================
        // 4. DETECTION DE SECURE MEDIA
        // ========================================

        var enabledFeatures = await _shellFeaturesManager
            .GetEnabledFeaturesAsync();

        var secureMediaEnabled = enabledFeatures.Any(
            feature =>
                feature.Id ==
                    "OrchardCore.Media.Security");


        // ========================================
        // 5. PERMISSIONS INDIVIDUELLES
        // ========================================

        foreach (var path in uniquePaths)
        {
            ct.ThrowIfCancellationRequested();

            if (!await _authorizationService.AuthorizeAsync(
                    User,
                    MediaPermissions.ManageMediaFolder,
                    (object)path))
            {
                return Forbid();
            }

            if (secureMediaEnabled &&
                !await _authorizationService.AuthorizeAsync(
                    User,
                    MediaPermissions.ViewMedia,
                    (object)path))
            {
                return Forbid();
            }
        }


        // ========================================
        // 6. RESOLUTION GROUPEE
        // ========================================

        var results = await _previewService
            .ResolveManyAsync(uniquePaths, ct);

        var enrichedItems = await EnrichPreviewBatchAsync(results, ct);

        // ========================================
        // 7. CONSTRUCTION DU RESULTAT
        // ========================================

        var availableCount = results.Count(
            media => media.Available);

        return Json(new
        {
            requestedCount,

            uniqueCount = uniquePaths.Count,

            availableCount,

            unavailableCount =
                results.Count - availableCount,

            items = enrichedItems
        });
    }


    private string? BuildThumbnailUrl(
    MediaPreviewResult preview)
    {
        if (!preview.Available ||
            preview.TypeMediaName is not
                (QuizMediaRules.Image or
                 QuizMediaRules.Video))
        {
            return preview.ThumbnailUrl;
        }

        var thumbnailUrl = Url.Action(
            nameof(Thumbnail),
            "MediaPreview",
            new
            {
                area = "AkibaQuiz.Api",

                path = preview.Path
            });

        if (string.IsNullOrWhiteSpace(thumbnailUrl) ||
            !thumbnailUrl.StartsWith('/') ||
            !Url.IsLocalUrl(thumbnailUrl))
        {
            return preview.ThumbnailUrl;
        }

        return thumbnailUrl;
    }

    private static MediaPreviewResult BuildEnrichedPreview(
    MediaPreviewResult preview,
    string? thumbnailUrl,
    MediaMetadataResult? metadata)
    {
        return new MediaPreviewResult
        {
            Path = preview.Path,

            Filename = preview.Filename,

            TypeMediaName = preview.TypeMediaName,

            MimeType = preview.MimeType,

            Url = preview.Url,

            ThumbnailUrl = thumbnailUrl,

            Available = preview.Available,

            ErrorCode = preview.ErrorCode,

            SizeBytes = preview.SizeBytes,

            Width =
                metadata?.Width
                ?? preview.Width,

            Height =
                metadata?.Height
                ?? preview.Height,

            DurationSeconds =
                metadata?.DurationSeconds
                ?? preview.DurationSeconds
        };
    }

    private async Task<MediaPreviewResult>
    EnrichPreviewAsync(
        MediaPreviewResult preview,
        bool allowProcessing,
        CancellationToken ct,
        CancellationToken? metadataBudget = null)
    {
        ct.ThrowIfCancellationRequested();

        if (!preview.Available ||
            !IsMediaProcessingEnabled())
        {
            return preview;
        }

        var thumbnailUrl =
            BuildThumbnailUrl(preview);

        MediaMetadataResult? metadata = null;

        var token = metadataBudget ?? ct;


        // ========================================
        // 1. VERIFICATION DU BUDGET
        // ========================================

        if (token.IsCancellationRequested)
        {
            return BuildEnrichedPreview(
                preview,
                thumbnailUrl,
                null);
        }


        // ========================================
        // 2. RESOLUTION DES SERVICES
        // ========================================

        var services =
            HttpContext.RequestServices;

        var logger =
            services.GetRequiredService<
                ILogger<MediaPreviewController>>();


        try
        {
            var shellSettings =
                services.GetRequiredService<
                    ShellSettings>();

            var metadataService =
                services.GetRequiredService<
                    MediaMetadataService>();


            // ====================================
            // 3. CONSULTATION DES METADONNEES
            // ====================================

            var resolution =
                await metadataService.ResolveAsync(
                    shellSettings.Name,
                    preview.Path,
                    allowProcessing,
                    token);

            metadata = resolution.Metadata;


            // ====================================
            // 4. DIAGNOSTIC DU CACHE
            // ====================================

            if (allowProcessing &&
                metadata is not null)
            {
                Response.Headers[
                    "X-Akiba-Media-Metadata-Cache"] =
                        resolution.FromCache
                            ? "HIT"
                            : "MISS";
            }

            if (resolution.WarningCode is not null)
            {
                logger.LogWarning(
                    "MEDIA METADATA WARNING Code={Code}",
                    resolution.WarningCode);
            }
        }
        catch (OperationCanceledException)
            when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
            when (token.IsCancellationRequested)
        {
            // Le budget d'enrichissement est épuisé.
            // La prévisualisation originale est conservée.
        }
        catch (Exception ex)
        {
            logger.LogWarning(
                ex,
                "MEDIA PREVIEW ENRICHMENT FAILED");
        }

        ct.ThrowIfCancellationRequested();


        // ========================================
        // 5. CONSTRUCTION DU RESULTAT
        // ========================================

        return BuildEnrichedPreview(
            preview,
            thumbnailUrl,
            metadata);
    }

    private static bool IsMediaProcessingEnabled()
    {
        return string.Equals(
            System.Environment.GetEnvironmentVariable(
                "AKIBA_MEDIA_PROCESSING_ENABLED"),
            "true",
            StringComparison.OrdinalIgnoreCase);
    }

    private async Task<IReadOnlyList<MediaPreviewResult>>
    EnrichPreviewBatchAsync(
        IReadOnlyList<MediaPreviewResult> items,
        CancellationToken ct)
    {
        using var timeout =
            new CancellationTokenSource(
                TimeSpan.FromSeconds(5));

        using var linked =
            CancellationTokenSource.CreateLinkedTokenSource(
                ct,
                timeout.Token);

        var results =
            new List<MediaPreviewResult>(
                items.Count);

        foreach (var item in items)
        {
            ct.ThrowIfCancellationRequested();

            var enriched =
                await EnrichPreviewAsync(
                    item,
                    allowProcessing: false,
                    ct: ct,
                    metadataBudget: linked.Token);

            results.Add(enriched);
        }

        return results;
    }
}