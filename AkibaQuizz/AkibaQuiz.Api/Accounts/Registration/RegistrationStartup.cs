using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using OrchardCore.Environment.Shell;
using OrchardCore.Modules;

namespace AkibaQuiz.Api.Accounts.Registration;

[Feature(RegistrationFeature.Id)]
public sealed class RegistrationStartup(ShellSettings shell) : StartupBase
{
    public override void ConfigureServices(IServiceCollection services)
    {
        var settings = RegistrationSettings.FromEnvironment(shell.Name);
        services.AddSingleton(settings);
        services.AddScoped<ConfirmationTokenCodec>();
        services.AddSingleton<RegistrationThrottle>();
        services.AddScoped<SqliteIdentityUniqueness>();
        services.AddScoped<StandardRoleGuard>();
        services.AddScoped<RegistrationReadiness>();
        services.AddScoped<IPermanentRegistrationService, PermanentRegistrationService>();
        // The native validators must accept the decided policy. Changes are
        // deliberately restricted to the explicitly configured isolated tenant.
        if (settings.Enabled)
        {
            services.PostConfigure<IdentityOptions>(options =>
            {
                options.User.RequireUniqueEmail = true;
                options.Password.RequiredLength = RegistrationPolicy.MinimumPasswordLength;
                options.Password.RequireDigit = false;
                options.Password.RequireLowercase = false;
                options.Password.RequireUppercase = false;
                options.Password.RequireNonAlphanumeric = false;
                options.Password.RequiredUniqueChars = 1;
                options.Lockout.AllowedForNewUsers = true;
                options.Lockout.MaxFailedAccessAttempts = 5;
                options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
                // Do not change global RequireConfirmedEmail: legacy accounts
                // keep their prior login behavior. New accounts are disabled
                // and locked until our separate confirmation succeeds.
            });
        }
    }
}
