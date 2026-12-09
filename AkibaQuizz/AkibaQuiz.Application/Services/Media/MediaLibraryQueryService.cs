using AkibaQuiz.Contracts.Models.Media;
using System;
using System.Collections.Generic;
using System.Linq;

namespace AkibaQuiz.Application.Services.Media;

public sealed class MediaLibraryQueryService
{
    public const int DefaultPageSize = 24;

    public const int MaxPageSize = 30;

    public const int MaxSearchLength = 80;


    public static bool IsValidKind(string? kind)
    {
        return kind == "All" ||
               QuizMediaRules.IsSupportedMediaType(kind);
    }


    public static bool IsValidSort(string? sort)
    {
        return sort is
            "NameAsc" or
            "NameDesc" or
            "SizeAsc" or
            "SizeDesc" or
            "DateAsc" or
            "DateDesc";
    }


    public MediaLibraryPage BuildPage(
        IReadOnlyList<MediaLibraryEntry> authorizedEntries,
        string folder,
        string search,
        string kind,
        string sort,
        int page,
        int pageSize)
    {
        ArgumentNullException.ThrowIfNull(
            authorizedEntries);

        search = search.Trim();

        if (search.Length > MaxSearchLength)
        {
            throw new ArgumentOutOfRangeException(
                nameof(search));
        }

        if (!IsValidKind(kind))
        {
            throw new ArgumentException(
                "Type de média invalide.",
                nameof(kind));
        }

        if (!IsValidSort(sort))
        {
            throw new ArgumentException(
                "Tri invalide.",
                nameof(sort));
        }

        page = Math.Max(1, page);

        pageSize = Math.Clamp(
            pageSize,
            1,
            MaxPageSize);


        // ========================================
        // 1. DOSSIERS
        // ========================================

        var folders = authorizedEntries
            .Where(entry => entry.IsDirectory)
            .OrderBy(
                entry => entry.Name,
                StringComparer.OrdinalIgnoreCase)
            .ThenBy(
                entry => entry.Path,
                StringComparer.Ordinal)
            .ToList();


        // ========================================
        // 2. FILTRAGE DES FICHIERS
        // ========================================

        IEnumerable<MediaLibraryEntry> files =
            authorizedEntries.Where(entry =>
                !entry.IsDirectory &&
                QuizMediaRules.IsSupportedMediaType(
                    entry.TypeMediaName));

        if (kind != "All")
        {
            files = files.Where(entry =>
                entry.TypeMediaName == kind);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            files = files.Where(entry =>
                entry.Name.Contains(
                    search,
                    StringComparison.OrdinalIgnoreCase));
        }


        // ========================================
        // 3. TRI
        // ========================================

        IOrderedEnumerable<MediaLibraryEntry> ordered =
            sort switch
            {
                "NameDesc" => files.OrderByDescending(
                    entry => entry.Name,
                    StringComparer.OrdinalIgnoreCase),

                "SizeAsc" => files.OrderBy(
                    entry => entry.SizeBytes),

                "SizeDesc" => files.OrderByDescending(
                    entry => entry.SizeBytes),

                "DateAsc" => files.OrderBy(
                    entry => entry.LastModifiedUtc),

                "DateDesc" => files.OrderByDescending(
                    entry => entry.LastModifiedUtc),

                _ => files.OrderBy(
                    entry => entry.Name,
                    StringComparer.OrdinalIgnoreCase)
            };

        var sortedFiles = ordered
            .ThenBy(
                entry => entry.Path,
                StringComparer.Ordinal)
            .ToList();


        // ========================================
        // 4. PAGINATION
        // ========================================

        var totalCount = sortedFiles.Count;

        var totalPages = (int)Math.Ceiling(
            totalCount / (double)pageSize);

        page = Math.Min(
            page,
            Math.Max(1, totalPages));

        var items = sortedFiles
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToList();


        // ========================================
        // 5. DOSSIER PARENT
        // ========================================

        string? parentFolder = null;

        if (!string.IsNullOrEmpty(folder))
        {
            var separator = folder.LastIndexOf('/');

            parentFolder = separator < 0
                ? string.Empty
                : folder[..separator];
        }


        // ========================================
        // 6. RESULTAT
        // ========================================

        return new MediaLibraryPage
        {
            Folder = folder,

            ParentFolder = parentFolder,

            Search = search,

            Kind = kind,

            Sort = sort,

            Page = page,

            PageSize = pageSize,

            TotalCount = totalCount,

            Folders = folders,

            Items = items
        };
    }
}