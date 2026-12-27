using OrchardCore.Modules;
using System.Net.Mail;
using System.Text;

namespace AkibaQuiz.Api.Accounts;

/// <summary>Validation locale du formulaire minimal. Ne crée aucun utilisateur.</summary>
[Feature(AccountFeature.Id)]
public sealed class RegistrationPolicy
{
    public const int MinimumPseudoLength = 3;
    public const int MaximumPseudoLength = 24;
    public const int MinimumPasswordLength = 15;
    public const int MaximumPasswordLength = 128;
    public const int MaximumEmailLength = 254;

    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "Admin", "Administrator", "AkibaQuiz", "AkibaQuizz", "Satsuki", "Reika", "Momo", "System"
    };

    public static string TrimPseudo(string? value) => (value ?? string.Empty).Trim();
    public static string TrimEmail(string? value) => (value ?? string.Empty).Trim();

    // expectedTermsVersion must originate from a trusted server-side source,
    // not from posted form fields. No terms are considered accepted here.
    public RegistrationCheck Validate(RegistrationInput input, string? expectedTermsVersion)
    {
        ArgumentNullException.ThrowIfNull(input);
        var issues = new List<RegistrationIssue>();
        var pseudo = TrimPseudo(input.Pseudo);
        if (pseudo.Length is < MinimumPseudoLength or > MaximumPseudoLength ||
            !pseudo.All(IsPseudoCharacter) || ContainsControl(input.Pseudo))
            issues.Add(RegistrationIssue.PseudoInvalid);
        else if (Reserved.Contains(pseudo))
            issues.Add(RegistrationIssue.PseudoReserved);

        var email = TrimEmail(input.Email);
        if (email.Length is 0 or > MaximumEmailLength || ContainsControl(input.Email) ||
            email.Any(char.IsWhiteSpace) || !MailAddress.TryCreate(email, out var address) ||
            !string.Equals(address.Address, email, StringComparison.Ordinal))
            issues.Add(RegistrationIssue.EmailInvalid);

        // Count Unicode scalar values; do not strip/truncate or change password
        // case. Refuse malformed UTF-16 so comparison/hashing cannot silently
        // replace distinct invalid sequences with the same replacement value.
        if (input.Password is null || input.Password.Length > MaximumPasswordLength * 2)
            issues.Add(RegistrationIssue.PasswordLength);
        else if (!TryCountScalars(input.Password, out var count) || input.Password.Contains('\0'))
            issues.Add(RegistrationIssue.PasswordInvalid);
        else if (count is < MinimumPasswordLength or > MaximumPasswordLength)
            issues.Add(RegistrationIssue.PasswordLength);

        if (!input.TermsAccepted)
            issues.Add(RegistrationIssue.TermsNotAccepted);
        if (string.IsNullOrWhiteSpace(expectedTermsVersion))
            issues.Add(RegistrationIssue.TermsUnavailable);
        else if (!string.Equals(expectedTermsVersion, input.DisplayedTermsVersion, StringComparison.Ordinal))
            issues.Add(RegistrationIssue.TermsVersionChanged);

        return new RegistrationCheck(issues);
    }

    private static bool IsPseudoCharacter(char c) =>
        c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '-' or '_';

    private static bool ContainsControl(string? value) => value?.Any(char.IsControl) == true;

    private static bool TryCountScalars(string value, out int count)
    {
        count = 0;
        var remainder = value.AsSpan();
        while (!remainder.IsEmpty)
        {
            var status = Rune.DecodeFromUtf16(remainder, out _, out var consumed);
            if (status != System.Buffers.OperationStatus.Done)
                return false;
            count++;
            remainder = remainder[consumed..];
        }
        return true;
    }
}
