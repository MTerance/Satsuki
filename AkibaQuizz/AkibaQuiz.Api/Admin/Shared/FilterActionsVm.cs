namespace AkibaQuiz.Api.Admin.Shared;

public sealed class FilterActionsVm
{
    public required string ResetUrl { get; init; }

    public string SubmitLabel { get; init; }
        = "Rechercher";

    public string ResetLabel { get; init; }
        = "Réinitialiser";
}