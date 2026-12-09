namespace AkibaQuiz.Contracts.Models.Media;

public sealed class MediaProcessingOptions
{
    // ========================================
    // EXECUTABLES
    // ========================================

    public string FFmpegPath { get; set; }
        = "ffmpeg";

    public string FFprobePath { get; set; }
        = "ffprobe";


    // ========================================
    // STOCKAGE
    // ========================================

    public string CachePath { get; set; }
        = string.Empty;

    public string TempPath { get; set; }
        = string.Empty;


    // ========================================
    // MINIATURES
    // ========================================

    public int ThumbnailMaxWidth { get; set; }
        = 480;

    public int ThumbnailMaxHeight { get; set; }
        = 270;

    public int ThumbnailQuality { get; set; }
        = 80;


    // ========================================
    // POSTERS VIDEO
    // ========================================

    public double VideoPosterPositionRatio { get; set; }
        = 0.10;

    public double VideoPosterMaxPositionSeconds { get; set; }
        = 10;


    // ========================================
    // LIMITES DE TRAITEMENT
    // ========================================

    public long MaxSourceBytes { get; set; }
        = 512L * 1024 * 1024;

    public long MaxImagePixels { get; set; }
        = 40_000_000;

    public long MaxThumbnailBytes { get; set; }
        = 2L * 1024 * 1024;
    public long MaxCacheBytes { get; set; }
    = 512L * 1024 * 1024;
    public int MetadataTimeoutSeconds { get; set; }
        = 15;

    public int ThumbnailTimeoutSeconds { get; set; }
        = 30;

    public int MaxConcurrentProcesses { get; set; }
        = 2;

    public int MaxProcessOutputBytes { get; set; }
        = 256 * 1024;

    public int MaxThreadsPerProcess { get; set; }
        = 2;


    // ========================================
    // VERSION DU PROFIL DE GENERATION
    // ========================================

    public string ProcessingProfileVersion { get; set; }
        = "1.0.0";
}