using System.Text.Json.Nodes;
using AkibaQuiz.Api.Accounts.Registration;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using OrchardCore.Modules;
using OrchardCore.Users;
using OrchardCore.Users.Events;
using OrchardCore.Users.Models;

namespace AkibaQuiz.Api.Accounts;

// Remains present when just the Accounts feature is enabled, even if the
// registration feature is closed. No legacy account has this metadata key.
[Feature(AccountFeature.Id)]
public sealed class PermanentAccountLoginGuard(IHttpContextAccessor accessor) : LoginFormEventBase
{
    public static bool AllowsLogin(User user)
    {
        if (!user.Properties.ContainsKey(PendingRegistration.PropertyKey)) return true;
        return user.IsEnabled && user.EmailConfirmed &&
            user.Properties[PendingRegistration.PropertyKey] is JsonObject meta &&
            meta["state"] is JsonValue state && state.TryGetValue<string>(out var value) && value == PendingRegistration.Active;
    }

    public override async Task<IActionResult> ValidatingLoginAsync(IUser user)
    {
        if (user is not User local || AllowsLogin(local)) return null!;
        if (accessor.HttpContext is { } http)
            await http.SignOutAsync(IdentityConstants.ExternalScheme);
        return new StatusCodeResult(StatusCodes.Status403Forbidden);
    }
}
