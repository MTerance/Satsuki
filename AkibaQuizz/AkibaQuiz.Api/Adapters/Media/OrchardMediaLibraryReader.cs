using AkibaQuiz.Application.Interfaces.Media;
using AkibaQuiz.Application.Services.Media;
using AkibaQuiz.Contracts.Models.Media;
using OrchardCore.Media;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace AkibaQuiz.Api.Adapters.Media;

public sealed class OrchardMediaLibraryReader
    : IMediaLibraryReader
{
    private readonly IMediaFileStore
        _mediaFileStore;


    public OrchardMediaLibraryReader(
        IMediaFileStore mediaFileStore)
    {
        _mediaFileStore = mediaFileStore;
    }


    public async Task<IReadOnlyList<MediaLibraryEntry>?>
        ReadFolderAsync(
            string folder,
            CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();


        // ========================================
        // 1. VALIDATION DU DOSSIER
        // ========================================

        var normalizedFolder = string.Empty;

        if (!string.IsNullOrEmpty(folder) &&
            !MediaPathValidator.TryNormalize(
                folder,
                out normalizedFolder))
        {
            return null;
        }


        // ========================================
        // 2. EXISTENCE DU DOSSIER
        // ========================================

        var directory = await _mediaFileStore
            .GetDirectoryInfoAsync(
                normalizedFolder);

        if (directory is null)
        {
            return null;
        }


        // ========================================
        // 3. ENUMERATION DU CONTENU
        // ========================================

        var results = new List<MediaLibraryEntry>();

        await foreach (var entry in _mediaFileStore
            .GetDirectoryContentAsync(normalizedFolder))
        {
            ct.ThrowIfCancellationRequested();

            if (!MediaPathValidator.TryNormalize(
                    entry.Path,
                    out var normalizedPath))
            {
                continue;
            }

            var mediaType = entry.IsDirectory
                ? null
                : QuizMediaRules.GetMediaType(
                    normalizedPath);

            if (!entry.IsDirectory &&
                mediaType is null)
            {
                continue;
            }

            results.Add(new MediaLibraryEntry
            {
                Path = normalizedPath,

                Name = entry.Name,

                IsDirectory = entry.IsDirectory,

                TypeMediaName = mediaType,

                SizeBytes = entry.IsDirectory
                    ? null
                    : entry.Length,

                LastModifiedUtc =
                    entry.LastModifiedUtc
            });
        }

        return results;
    }
}