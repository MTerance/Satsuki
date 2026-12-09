using System;
using System.Collections.Generic;

namespace AkibaQuiz.Contracts.Models.Media;

public sealed class MediaLibraryPage
{
    public string Folder { get; init; } = string.Empty;

    public string? ParentFolder { get; init; }

    public string Search { get; init; } = string.Empty;

    public string Kind { get; init; } = "All";

    public string Sort { get; init; } = "NameAsc";

    public int Page { get; init; } = 1;

    public int PageSize { get; init; } = 24;

    public int TotalCount { get; init; }

    public int TotalPages =>
        (int)Math.Ceiling(
            TotalCount / (double)PageSize);

    public IReadOnlyList<MediaLibraryEntry> Folders
    {
        get;
        init;
    } = [];

    public IReadOnlyList<MediaLibraryEntry> Items
    {
        get;
        init;
    } = [];
}