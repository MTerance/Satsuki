using AkibaQuiz.Application.Interfaces.Media;
using AkibaQuiz.Contracts.Models.Media;


namespace AkibaQuiz.Application.Services.Media;

public sealed class MediaPreviewService
    : IMediaPreviewService
{
    private readonly IMediaStorageProvider
        _mediaStorageProvider;


    public MediaPreviewService(
        IMediaStorageProvider mediaStorageProvider)
    {
        _mediaStorageProvider =
            mediaStorageProvider;
    }


    public async Task<MediaPreviewResult> ResolveAsync(
        string path,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();


        // ========================================
        // 1. VALIDATION DU CHEMIN
        // ========================================

        if (!MediaPathValidator.TryNormalize(
                path,
                out var normalizedPath))
        {
            return Unavailable(
                string.Empty,
                string.Empty,
                "InvalidPath");
        }


        // ========================================
        // 2. IDENTIFICATION DU TYPE
        // ========================================

        var mediaType =
            QuizMediaRules.GetMediaType(normalizedPath);

        if (mediaType is null)
        {
            return Unavailable(
                normalizedPath,
                string.Empty,
                "UnsupportedFormat");
        }


        // ========================================
        // 3. CONSULTATION DU STOCKAGE
        // ========================================

        var file = await _mediaStorageProvider
            .GetFileInfoAsync(normalizedPath, ct);

        ct.ThrowIfCancellationRequested();

        if (file is null)
        {
            return Unavailable(
                normalizedPath,
                mediaType,
                "FileNotFound");
        }


        // ========================================
        // 4. VERIFICATION DE L'URL
        // ========================================

        if (string.IsNullOrWhiteSpace(file.PublicUrl))
        {
            return Unavailable(
                normalizedPath,
                mediaType,
                "InvalidPublicUrl");
        }


        // ========================================
        // 5. CONSTRUCTION DU RESULTAT
        // ========================================

        return new MediaPreviewResult
        {
            Path = normalizedPath,

            Filename = file.Filename,

            TypeMediaName = mediaType,

            MimeType = file.MimeType,

            Url = file.PublicUrl,

            ThumbnailUrl = null,

            Available = true,

            ErrorCode = null,

            SizeBytes = file.SizeBytes,

            Width = null,

            Height = null,

            DurationSeconds = null
        };
    }


    // ========================================
    // RESOLUTION GROUPEE DES MEDIAS
    // ========================================

    public async Task<IReadOnlyList<MediaPreviewResult>>
        ResolveManyAsync(
            IReadOnlyList<string> paths,
            CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(paths);

        ct.ThrowIfCancellationRequested();

        if (paths.Count > QuizMediaRules.MaxAssociations)
        {
            throw new ArgumentOutOfRangeException(
                nameof(paths),
                $"Maximum {QuizMediaRules.MaxAssociations} médias.");
        }

        var results = new List<MediaPreviewResult>(
            paths.Count);

        var processedPaths = new HashSet<string>(
            StringComparer.Ordinal);

        foreach (var path in paths)
        {
            ct.ThrowIfCancellationRequested();

            if (!processedPaths.Add(path))
            {
                continue;
            }

            var result = await ResolveAsync(
                path,
                ct);

            results.Add(result);
        }

        return results;
    }

    // ========================================
    // RESULTAT INDISPONIBLE
    // ========================================

    private static MediaPreviewResult Unavailable(
        string path,
        string mediaType,
        string errorCode)
    {
        return new MediaPreviewResult
        {
            Path = path,

            Filename = Path.GetFileName(path),

            TypeMediaName = mediaType,

            Available = false,

            ErrorCode = errorCode,

            Url = null,

            ThumbnailUrl = null
        };
    }
}