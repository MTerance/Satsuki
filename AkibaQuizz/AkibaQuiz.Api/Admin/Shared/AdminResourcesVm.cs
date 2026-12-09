namespace AkibaQuiz.Api.Admin.Shared;

public sealed class AdminResourcesVm
{
    public bool LoadJavaScript { get; init; }
    public bool LoadTagAutocomplete { get; init; } = false;
    public bool LoadMediaPicker { get; init; } = false;
    public bool LoadMediaPreview { get; init; } = false;
    public bool LoadMediaEditor { get; init; } = false;
}