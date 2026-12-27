using OrchardCore.Modules;
using System.Security.Claims;

namespace AkibaQuiz.Api.Accounts;

public interface IAccountIdentityService
{
    Task<string?> ResolveUserIdAsync(ClaimsPrincipal principal);
}

/// <summary>Résout une référence stable ; ne confère aucune autorisation.</summary>
[Feature(AccountFeature.Id)]
public sealed class AccountIdentityService(INativeAccountReader accounts) : IAccountIdentityService
{
    public async Task<string?> ResolveUserIdAsync(ClaimsPrincipal principal)
    {
        ArgumentNullException.ThrowIfNull(principal);
        // Ignore identifiers supplied by an anonymous or secondary identity;
        // never infer the permanent id from Name, e-mail or the HTTP body.
        if (principal.Identity is not ClaimsIdentity { IsAuthenticated: true } identity)
            return null;

        var ids = identity.FindAll(ClaimTypes.NameIdentifier).ToArray();
        if (ids.Length != 1 || string.IsNullOrWhiteSpace(ids[0].Value))
            return null;

        var nativeId = await accounts.FindStableIdAsync(ids[0].Value);
        return string.Equals(nativeId, ids[0].Value, StringComparison.Ordinal) ? nativeId : null;
    }
}
