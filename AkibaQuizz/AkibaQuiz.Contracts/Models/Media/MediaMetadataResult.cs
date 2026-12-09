namespace AkibaQuiz.Contracts.Models.Media;

public sealed class MediaMetadataResult
{
    public bool Success { get; init; }

    public string? ErrorCode { get; init; }


    // ========================================
    // FORMAT
    // ========================================

    public string TypeMediaName { get; init; }
        = string.Empty;

    public string? FormatName { get; init; }

    public long? SizeBytes { get; init; }


    // ========================================
    // IMAGE / VIDEO
    // ========================================

    public int? Width { get; init; }

    public int? Height { get; init; }

    public string? VideoCodec { get; init; }
    public int? VideoStreamIndex { get; init; }
    public double? FrameRate { get; init; }


    // ========================================
    // AUDIO / VIDEO
    // ========================================

    public double? DurationSeconds { get; init; }

    public long? BitRate { get; init; }


    // ========================================
    // AUDIO
    // ========================================

    public string? AudioCodec { get; init; }

    public int? AudioChannels { get; init; }

    public int? AudioSampleRate { get; init; }
}