namespace AkibaQuiz.Api.Admin.Shared;

public sealed class PaginationVm
{
    public int CurrentPage { get; init; }

    public long TotalPages { get; init; }

    public long TotalCount { get; init; }

    public long FirstResult { get; init; }

    public long LastResult { get; init; }

    public string? FirstPageUrl { get; init; }

    public string? PreviousPageUrl { get; init; }

    public string? NextPageUrl { get; init; }

    public string? LastPageUrl { get; init; }

    public bool HasPreviousPage =>
        CurrentPage > 1;

    public bool HasNextPage =>
        CurrentPage < TotalPages;

    public long DisplayTotalPages =>
        Math.Max(1L, TotalPages);
}