using AkibaQuiz.Contracts.Models.Media;

namespace AkibaQuiz.Application.Interfaces.Media;

public interface IMediaThumbnailCache
{
    // ========================================
    // CONSULTATION DES METADONNEES
    // ========================================

    Task<MediaMetadataResult?> TryGetMetadataAsync(
        MediaCacheKey key,
        CancellationToken ct = default);


    // ========================================
    // STOCKAGE DES METADONNEES
    // ========================================

    Task StoreMetadataAsync(
        MediaCacheKey key,
        MediaMetadataResult metadata,
        CancellationToken ct = default);


    // ========================================
    // LECTURE D'UNE MINIATURE
    // ========================================

    Task<Stream?> TryOpenThumbnailAsync(
        MediaCacheKey key,
        CancellationToken ct = default);


    // ========================================
    // STOCKAGE D'UNE MINIATURE
    // ========================================

    Task StoreThumbnailAsync(
        MediaCacheKey key,
        Stream content,
        CancellationToken ct = default);
}