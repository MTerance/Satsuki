using OrchardCore.Modules;
namespace AkibaQuiz.Api.Accounts;

/// <summary>
/// Preliminary validation, not a reservation, authorization to sign up or write.
/// REG-B.2 must enforce the same policy and atomic uniqueness at creation time.
/// No public controller exposes this result in REG-B.1.
/// </summary>
[Feature(AccountFeature.Id)]
public sealed class AccountRegistrationPreflight(RegistrationPolicy policy, INativeAccountReader accounts)
{
    public async Task<RegistrationCheck> CheckAsync(RegistrationInput input, string? expectedTermsVersion)
    {
        var result = policy.Validate(input, expectedTermsVersion);
        if (!result.IsValid)
            return result;

        // UserManager applies Orchard's native normalizer. Both checks are run so
        // there is no separate duplicate-email or duplicate-pseudo result.
        var pseudoTaken = await accounts.IsPseudoTakenAsync(RegistrationPolicy.TrimPseudo(input.Pseudo));
        var emailTaken = await accounts.IsEmailTakenAsync(RegistrationPolicy.TrimEmail(input.Email));
        return pseudoTaken || emailTaken
            ? new RegistrationCheck([RegistrationIssue.IdentityUnavailable])
            : result;
    }
}
