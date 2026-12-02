using System.Collections.Generic;

namespace AkibaQuiz.Api.Admin.Shared;

public sealed record SelectOptionVm(
    string Value,
    string Label);

public sealed class SelectFieldVm
{
    public required string Id { get; init; }

    public required string Name { get; init; }

    public required string Label { get; init; }

    public string? SelectedValue { get; init; }

    public string? EmptyOptionLabel { get; init; }

    public IReadOnlyList<SelectOptionVm>
        Options
    { get; init; } = [];

    public bool Required { get; init; }
}