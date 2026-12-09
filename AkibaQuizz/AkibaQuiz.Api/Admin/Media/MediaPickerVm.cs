using AkibaQuiz.Contracts.Models.Media;

namespace AkibaQuiz.Api.Admin.Media;

public sealed class MediaPickerVm
{
    public string Id { get; init; } =
        "akiba-media-picker";

    public string Title { get; init; } =
        "Médiathèque AkibaQuizz";

    public string InitialFolder { get; init; } =
        string.Empty;

    public int PageSize { get; init; } = 24;

    public bool Multiple { get; init; } = true;

    public int MaxSelection { get; init; } =
        QuizMediaRules.MaxAssociations;
}