namespace AkibaQuiz.Api.Accounts.Registration;

public enum RegistrationPageKind { Form, Notice, Confirm, Activated, InvalidActivation }
public sealed class RegistrationPage
{
    public RegistrationPageKind Kind { get; init; }
    public string Pseudo { get; init; } = "";
    public string Email { get; init; } = "";
    public string TermsVersion { get; init; } = "";
    public string TermsUrl { get; init; } = "";
    public IReadOnlyList<RegistrationIssue> Issues { get; init; } = Array.Empty<RegistrationIssue>();
    public bool InvalidForm { get; init; }
}
