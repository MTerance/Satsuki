using System.Security.Cryptography;
using System.Text.Json;

using AkibaQuiz.Contracts.Models.Media;

namespace AkibaQuiz.Application.Services.Media;

public static class MediaCacheKeyFactory
{
    // ========================================
    // CREATION DE LA CLE
    // ========================================

    public static MediaCacheKey? TryCreate(
        string tenantId,
        MediaStorageFileInfo source,
        MediaProcessingOptions options)
    {
        ArgumentNullException.ThrowIfNull(source);

        ArgumentNullException.ThrowIfNull(options);

        if (string.IsNullOrWhiteSpace(tenantId) ||
            tenantId.Any(char.IsControl))
        {
            throw new ArgumentException(
                "Identifiant de tenant invalide.",
                nameof(tenantId));
        }

        if (!MediaPathValidator.TryNormalize(
                source.Path,
                out var normalizedPath))
        {
            return null;
        }

        if (source.SizeBytes <= 0 ||
            source.SizeBytes > options.MaxSourceBytes)
        {
            return null;
        }


        // Une date fiable est indispensable
        // pour utiliser le cache persistant.

        if (source.LastModifiedUtc is not DateTime modified ||
            modified == default ||
            modified.Kind != DateTimeKind.Utc)
        {
            return null;
        }

        return new MediaCacheKey(
            tenantId,
            normalizedPath,
            source.SizeBytes,
            modified,
            BuildProcessingProfile(options));
    }


    // ========================================
    // EMPREINTE DU PROFIL DE TRAITEMENT
    // ========================================

    private static string BuildProcessingProfile(
        MediaProcessingOptions options)
    {
        var profile = new
        {
            Version =
                options.ProcessingProfileVersion,

            Format = "webp",

            Width =
                options.ThumbnailMaxWidth,

            Height =
                options.ThumbnailMaxHeight,

            Quality =
                options.ThumbnailQuality,

            PosterRatio =
                options.VideoPosterPositionRatio,

            PosterMaxSeconds =
                options.VideoPosterMaxPositionSeconds,

            MaxSourceBytes =
                options.MaxSourceBytes,

            MaxImagePixels =
                options.MaxImagePixels,

            MaxThumbnailBytes =
                options.MaxThumbnailBytes
        };

        var bytes =
            JsonSerializer.SerializeToUtf8Bytes(
                profile);

        return Convert.ToHexString(
                SHA256.HashData(bytes))
            .ToLowerInvariant();
    }
}