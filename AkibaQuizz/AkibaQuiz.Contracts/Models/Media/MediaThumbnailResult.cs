namespace AkibaQuiz.Contracts.Models.Media;

public sealed class MediaThumbnailResult
{
    public bool Success { get; init; }

    public string? ErrorCode { get; init; }


    // ========================================
    // MINIATURE GENEREE
    // ========================================

    public string? Format { get; init; }

    public string? MimeType { get; init; }

    public int? Width { get; init; }

    public int? Height { get; init; }

    public long? SizeBytes { get; init; }


    // ========================================
    // POSTER VIDEO
    // ========================================

    public double? PositionSeconds { get; init; }
}