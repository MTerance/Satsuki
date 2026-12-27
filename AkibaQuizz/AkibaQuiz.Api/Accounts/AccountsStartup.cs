using Microsoft.Extensions.DependencyInjection;
using OrchardCore.Modules;
using OrchardCore.Users.Events;

namespace AkibaQuiz.Api.Accounts;

// The base module's Startup remains unchanged. No native registration, reset,
// SMTP, global identity configuration, role creation or route is enabled here.
[Feature(AccountFeature.Id)]
public sealed class AccountsStartup : StartupBase
{
    public override void ConfigureServices(IServiceCollection services)
    {
        services.AddSingleton<RegistrationPolicy>();
        services.AddScoped<INativeAccountReader, OrchardAccountReader>();
        services.AddScoped<IAccountIdentityService, AccountIdentityService>();
        services.AddScoped<AccountRegistrationPreflight>();
        services.AddScoped<ILoginFormEvent, PermanentAccountLoginGuard>();
    }
}
