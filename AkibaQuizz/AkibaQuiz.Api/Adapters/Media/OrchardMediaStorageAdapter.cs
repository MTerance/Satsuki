using AkibaQuiz.Application.Interfaces.Media;
using AkibaQuiz.Application.Services.Media;
using AkibaQuiz.Contracts.Models.Media;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.Logging;
using OrchardCore.Media;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace AkibaQuiz.Api.Adapters.Media;

public sealed class OrchardMediaStorageAdapter
    : IMediaStorageProvider
{
    private readonly IMediaFileStore
        _mediaFileStore;

    private readonly ILogger<OrchardMediaStorageAdapter>
        _logger;

    private static readonly FileExtensionContentTypeProvider
        ContentTypeProvider = new();


    public OrchardMediaStorageAdapter(
        IMediaFileStore mediaFileStore,
        ILogger<OrchardMediaStorageAdapter> logger)
    {
        _mediaFileStore = mediaFileStore;

        _logger = logger;
    }


    public async Task<MediaStorageFileInfo?> GetFileInfoAsync(
        string path,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();


        // ========================================
        // 1. CONSULTATION DU STOCKAGE ORCHARD
        // ========================================

        var file = await _mediaFileStore
            .GetFileInfoAsync(path);

        ct.ThrowIfCancellationRequested();

        if (!MediaPathValidator.TryNormalize(
        path,
        out var normalizedPath))
        {
            return null;
        }

        if (file is null || file.IsDirectory)
        {
            return null;
        }


        // ========================================
        // 2. RESOLUTION DE L'URL PUBLIQUE
        // ========================================

        string? publicUrl = _mediaFileStore
            .MapPathToPublicUrl(normalizedPath);

        if (!IsSupportedPublicUrl(publicUrl))
        {
            _logger.LogWarning(
                "MEDIA PREVIEW URL INVALID Path={Path}",
                normalizedPath);

            publicUrl = null;
        }


        // ========================================
        // 3. RESOLUTION DU TYPE MIME
        // ========================================

        ContentTypeProvider.TryGetContentType(
            file.Name,
            out var mimeType);


        // ========================================
        // 4. CONVERSION VERS LE CONTRAT NEUTRE
        // ========================================

        DateTime? lastModifiedUtc =
    file.LastModifiedUtc == default
        ? null
        : DateTime.SpecifyKind(
            file.LastModifiedUtc,
            DateTimeKind.Utc);

        return new MediaStorageFileInfo
        {
            Path = normalizedPath,

            Filename = file.Name,

            SizeBytes = file.Length,

            MimeType = mimeType,

            PublicUrl = publicUrl,

            LastModifiedUtc = lastModifiedUtc
        };
    }


    // ============================================
    // LECTURE DU CONTENU BINAIRE
    // ============================================

    public async Task<Stream?> OpenReadAsync(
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
            return null;
        }


        // ========================================
        // 2. CONSULTATION DU STOCKAGE
        // ========================================

        var file = await _mediaFileStore
            .GetFileInfoAsync(normalizedPath);

        ct.ThrowIfCancellationRequested();

        if (file is null || file.IsDirectory)
        {
            return null;
        }


        // ========================================
        // 3. OUVERTURE DU FLUX
        // ========================================

        Stream? stream = null;

        try
        {
            stream = await _mediaFileStore
                .GetFileStreamAsync(file);


            // ====================================
            // 4. VERIFICATION DE L'ANNULATION
            // ====================================

            ct.ThrowIfCancellationRequested();


            // ====================================
            // 5. VALIDATION DU FLUX
            // ====================================

            if (stream is null || !stream.CanRead)
            {
                throw new IOException(
                    "Le flux du média n'est pas lisible.");
            }


            // ====================================
            // 6. TRANSFERT A L'APPELANT
            // ====================================

            return stream;
        }
        catch
        {
            if (stream is not null)
            {
                await stream.DisposeAsync();
            }

            throw;
        }
    }

    // ========================================
    // VALIDATION DES URL
    // ========================================

    private static bool IsSupportedPublicUrl(
        string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
            return false;

        if (url.Contains('\\') ||
            url.Any(char.IsControl))
        {
            return false;
        }

        return url.StartsWith('/') &&
               !url.StartsWith(
                   "//",
                   StringComparison.Ordinal);
    }
}