namespace AkibaQuiz.Api.Admin.Shared;

public sealed class AdminResourcesVm
{
    public bool LoadJavaScript { get; init; }
    public bool LoadTagAutocomplete { get; init; } = false;
}