namespace AkibaQuiz.Api.Accounts;

// Never log or serialize this transient input as an audit event. Not a record:
// the compiler-generated record ToString would include the password.
public sealed class RegistrationInput
{
    public string? Pseudo { get; init; }
    public string? Email { get; init; }
    public string? Password { get; init; }
    public bool TermsAccepted { get; init; }
    public string? DisplayedTermsVersion { get; init; }
}

public enum RegistrationIssue
{
    PseudoInvalid,
    PseudoReserved,
    EmailInvalid,
    PasswordLength,
    PasswordInvalid,
    TermsNotAccepted,
    TermsVersionChanged,
    TermsUnavailable,
    IdentityUnavailable
}

// The result deliberately does not retain the password or any personal data.
public sealed class RegistrationCheck
{
    internal RegistrationCheck(IEnumerable<RegistrationIssue> issues)
    {
        Issues = Array.AsReadOnly(issues.ToArray());
    }

    public IReadOnlyList<RegistrationIssue> Issues { get; }
    public bool IsValid => Issues.Count == 0;
}
