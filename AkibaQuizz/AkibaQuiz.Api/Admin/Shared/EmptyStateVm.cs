namespace AkibaQuiz.Api.Admin.Shared;

public sealed class EmptyStateVm
{
    public required string Title { get; init; }

    public string? Description { get; init; }

    public string? ActionLabel { get; init; }

    public string? ActionUrl { get; init; }
}