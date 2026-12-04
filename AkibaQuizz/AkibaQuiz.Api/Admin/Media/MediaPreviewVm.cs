namespace AkibaQuiz.Api.Admin.Media;

public sealed class MediaPreviewVm
{
    // ========================================
    // IDENTIFICATION
    // ========================================

    public string Path { get; init; } = string.Empty;

    public string Filename { get; init; } = string.Empty;

    public string TypeMediaName { get; init; } = string.Empty;

    public string? MimeType { get; init; }


    // ========================================
    // RESSOURCES DE PREVISUALISATION
    // ========================================

    public string? Url { get; init; }

    public string? ThumbnailUrl { get; init; }


    // ========================================
    // DISPONIBILITE
    // ========================================

    public bool Available { get; init; }

    public string? ErrorCode { get; init; }


    // ========================================
    // METADONNEES TECHNIQUES
    // ========================================

    public long? SizeBytes { get; init; }

    public int? Width { get; init; }

    public int? Height { get; init; }

    public double? DurationSeconds { get; init; }
}