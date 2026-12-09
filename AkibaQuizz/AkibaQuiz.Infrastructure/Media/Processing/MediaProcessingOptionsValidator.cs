using AkibaQuiz.Contracts.Models.Media;

namespace AkibaQuiz.Infrastructure.Media.Processing;

public static class MediaProcessingOptionsValidator
{
    public static void Validate(
        MediaProcessingOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);


        // ====================================
        // EXECUTABLES
        // ====================================

        ValidateExecutable(
            options.FFmpegPath,
            "ffmpeg",
            nameof(options.FFmpegPath));

        ValidateExecutable(
            options.FFprobePath,
            "ffprobe",
            nameof(options.FFprobePath));


        // ====================================
        // TIMEOUTS
        // ====================================

        EnsureRange(
            options.MetadataTimeoutSeconds,
            1, 120,
            nameof(options.MetadataTimeoutSeconds));

        EnsureRange(
            options.ThumbnailTimeoutSeconds,
            1, 300,
            nameof(options.ThumbnailTimeoutSeconds));


        // ====================================
        // RESSOURCES
        // ====================================

        EnsureRange(
            options.MaxConcurrentProcesses,
            1, 8,
            nameof(options.MaxConcurrentProcesses));

        EnsureRange(
            options.MaxThreadsPerProcess,
            1, 8,
            nameof(options.MaxThreadsPerProcess));

        EnsureRange(
            options.MaxProcessOutputBytes,
            4096,
            4 * 1024 * 1024,
            nameof(options.MaxProcessOutputBytes));


        // ====================================
        // MINIATURES
        // ====================================

        EnsureRange(
            options.ThumbnailMaxWidth,
            1, 4096,
            nameof(options.ThumbnailMaxWidth));

        EnsureRange(
            options.ThumbnailMaxHeight,
            1, 4096,
            nameof(options.ThumbnailMaxHeight));

        EnsureRange(
            options.ThumbnailQuality,
            0, 100,
            nameof(options.ThumbnailQuality));


        // ====================================
        // LIMITES DE TAILLE
        // ====================================

        if (options.MaxSourceBytes <= 0 ||
            options.MaxImagePixels <= 0 ||
            options.MaxThumbnailBytes <= 0)
        {
            throw new ArgumentException(
                "Les limites de traitement doivent être positives.");
        }

        if (options.MaxCacheBytes < options.MaxThumbnailBytes ||
    options.MaxCacheBytes < 65536)
        {
            throw new ArgumentException(
                "La capacité du cache multimédia est insuffisante.",
                nameof(options.MaxCacheBytes));
        }
        // ====================================
        // POSTERS VIDEO
        // ====================================

        if (!double.IsFinite(
                options.VideoPosterPositionRatio) ||
            options.VideoPosterPositionRatio < 0 ||
            options.VideoPosterPositionRatio > 1)
        {
            throw new ArgumentException(
                "Ratio d'extraction vidéo invalide.");
        }

        if (!double.IsFinite(
                options.VideoPosterMaxPositionSeconds) ||
            options.VideoPosterMaxPositionSeconds < 0)
        {
            throw new ArgumentException(
                "Position maximale d'extraction invalide.");
        }


        // ====================================
        // VERSION DU PROFIL
        // ====================================

        if (string.IsNullOrWhiteSpace(
                options.ProcessingProfileVersion))
        {
            throw new ArgumentException(
                "La version du profil est obligatoire.");
        }
    }


    private static void EnsureRange(
        int value,
        int minimum,
        int maximum,
        string name)
    {
        if (value < minimum || value > maximum)
        {
            throw new ArgumentOutOfRangeException(
                name,
                value,
                $"Valeur attendue entre {minimum} et {maximum}.");
        }
    }


    private static void ValidateExecutable(
        string path,
        string defaultName,
        string parameterName)
    {
        if (string.IsNullOrWhiteSpace(path) ||
            path.Any(char.IsControl))
        {
            throw new ArgumentException(
                "Chemin d'exécutable invalide.",
                parameterName);
        }

        var valid =
            Path.IsPathFullyQualified(path) ||

            string.Equals(
                path,
                defaultName,
                StringComparison.OrdinalIgnoreCase) ||

            string.Equals(
                path,
                defaultName + ".exe",
                StringComparison.OrdinalIgnoreCase);

        if (!valid)
        {
            throw new ArgumentException(
                "Un chemin absolu ou le nom standard " +
                "de l'exécutable est obligatoire.",
                parameterName);
        }
    }
}