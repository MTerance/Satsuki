using AkibaQuiz.Contracts.Models.Media;

namespace AkibaQuiz.Application.Interfaces.Media;

public interface IMediaProcessor
{
    // ========================================
    // EXTRACTION DES METADONNEES
    // ========================================

    Task<MediaMetadataResult> ReadMetadataAsync(
        string localInputPath,
        string mediaType,
        CancellationToken ct = default);


    // ========================================
    // GENERATION D'UNE MINIATURE
    // ========================================

    Task<MediaThumbnailResult> GenerateThumbnailAsync(
        string localInputPath,
        string localOutputPath,
        string mediaType,
        double? positionSeconds = null,
        CancellationToken ct = default);
}