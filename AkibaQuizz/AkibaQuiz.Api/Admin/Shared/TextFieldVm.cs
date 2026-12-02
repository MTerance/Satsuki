namespace AkibaQuiz.Api.Admin.Shared;

public sealed class TextFieldVm
{
    public required string Id { get; init; }

    public required string Name { get; init; }

    public required string Label { get; init; }

    public string? Value { get; init; }

    public string? Placeholder { get; init; }

    public string InputType { get; init; } = "text";

    public int? MaxLength { get; init; }

    public string? HelpText { get; init; }

    public bool Required { get; init; }
}