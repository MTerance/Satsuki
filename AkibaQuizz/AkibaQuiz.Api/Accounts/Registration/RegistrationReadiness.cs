using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using OrchardCore.Environment.Shell;
using OrchardCore.Environment.Extensions.Features;
using OrchardCore.Modules;
using OrchardCore.Users;

namespace AkibaQuiz.Api.Accounts.Registration;

[Feature(RegistrationFeature.Id)]
public sealed class RegistrationReadiness(RegistrationSettings settings, IShellFeaturesManager features,
    SqliteIdentityUniqueness uniqueness, StandardRoleGuard roles, UserManager<IUser> users,
    ILogger<RegistrationReadiness> logger)
{
    public async Task<bool> IsReadyAsync(CancellationToken ct)
    {
        if (!settings.Enabled) return false;
        try
        {
            // Never run two public registration paths in the same tenant.
            if ((await features.GetEnabledFeaturesAsync()).Any(f => f.Id == "OrchardCore.Users.Registration"))
                return Blocked("Native registration enabled");
            var options = users.Options;
            if (!users.SupportsUserLockout || !users.SupportsUserEmail || !users.SupportsUserRole ||
                !options.User.RequireUniqueEmail || !options.Lockout.AllowedForNewUsers ||
                options.Lockout.MaxFailedAccessAttempts != 5 || options.Lockout.DefaultLockoutTimeSpan != TimeSpan.FromMinutes(15) ||
                options.Password.RequiredLength != 15 || options.Password.RequiredUniqueChars > 1 ||
                options.Password.RequireDigit || options.Password.RequireLowercase || options.Password.RequireUppercase || options.Password.RequireNonAlphanumeric)
                return Blocked("Native Identity options incompatible");
            if (!await uniqueness.IsReadyAsync(ct)) return Blocked("SQLite uniqueness indexes missing or divergent");
            if (!await roles.IsSafeAsync()) return Blocked("Standard role missing, nonempty or privileged effective permissions");
            return true;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception)
        {
            // Avoid exception contents (connection strings, e-mail addresses etc.) in logs.
            logger.LogWarning("REG-B2 readiness check failed; registration remains closed.");
            return false;
        }
    }

    private bool Blocked(string reason)
    {
        logger.LogInformation("REG-B2 closed: {Reason}.", reason);
        return false;
    }
}
