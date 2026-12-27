using System.Reflection;
using System.Security.Claims;
using AkibaQuiz.Api.Accounts;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using OrchardCore.Users;
using Xunit;

namespace AkibaQuiz.Web.Tests.Accounts;

public sealed class RegB1AccountTests
{
    private const string Terms = "terms-1"; // Fixture only; not production legal text.
    private const string GoodPassword = "a long passphrase";
    private static RegistrationInput Input(string? pseudo = "Akiba_Fan-42", string? email = "fan@example.test",
        string? password = GoodPassword, bool accept = true, string? version = Terms) => new()
    {
        Pseudo = pseudo,
        Email = email,
        Password = password,
        TermsAccepted = accept,
        DisplayedTermsVersion = version
    };

    [Fact]
    public void Manifest_preserves_the_main_feature_and_separates_accounts()
    {
        var assembly = typeof(AccountsStartup).Assembly;
        var features = assembly.GetCustomAttributes<OrchardCore.Modules.Manifest.FeatureAttribute>()
            .Where(a => a.GetType() == typeof(OrchardCore.Modules.Manifest.FeatureAttribute)).ToArray();
        Assert.Equal(3, features.Length);
        var legacy = Assert.Single(features.Where(f => f.Id == "AkibaQuiz.Api"));
        Assert.Empty(legacy.Dependencies);
        var accounts = Assert.Single(features.Where(f => f.Id == AccountFeature.Id));
        Assert.Contains("AkibaQuiz.Api", accounts.Dependencies);
        Assert.Contains("OrchardCore.Users", accounts.Dependencies);
        Assert.Contains("OrchardCore.Roles", accounts.Dependencies);
        Assert.DoesNotContain("OrchardCore.Users.Registration", accounts.Dependencies);
        Assert.DoesNotContain("OrchardCore.Email", accounts.Dependencies);
        Assert.Equal(AccountFeature.Id, typeof(AccountsStartup)
            .GetCustomAttribute<OrchardCore.Modules.FeatureAttribute>()!.FeatureName);
        foreach (var serviceType in new[] { typeof(RegistrationPolicy), typeof(OrchardAccountReader),
                     typeof(AccountIdentityService), typeof(AccountRegistrationPreflight) })
            Assert.Equal(AccountFeature.Id, serviceType.GetCustomAttribute<OrchardCore.Modules.FeatureAttribute>()!.FeatureName);
        Assert.Null(typeof(AkibaQuiz.Api.Startup).GetCustomAttribute<OrchardCore.Modules.FeatureAttribute>());
    }

    [Fact]
    public void Startup_registers_only_account_services_not_identity_or_routes()
    {
        var services = new ServiceCollection();
        new AccountsStartup().ConfigureServices(services);
        Assert.Equal(5, services.Count);
        Assert.Contains(services, x => x.ServiceType == typeof(RegistrationPolicy) && x.Lifetime == ServiceLifetime.Singleton);
        Assert.Contains(services, x => x.ServiceType == typeof(INativeAccountReader) && x.ImplementationType == typeof(OrchardAccountReader) && x.Lifetime == ServiceLifetime.Scoped);
        Assert.Contains(services, x => x.ServiceType == typeof(IAccountIdentityService));
        Assert.Contains(services, x => x.ServiceType == typeof(AccountRegistrationPreflight));
        Assert.DoesNotContain(services, x => x.ServiceType == typeof(UserManager<IUser>));
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("abc123ABC_-xyz")]
    [InlineData("   Akiba-Fan_9   ")]
    [InlineData("123456789012345678901234")]
    public void Valid_pseudo(string pseudo) => Assert.True(new RegistrationPolicy().Validate(Input(pseudo: pseudo), Terms).IsValid);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("ab")]
    [InlineData("1234567890123456789012345")]
    [InlineData("fan name")]
    [InlineData("Rêika")]
    [InlineData("abc\r\n")]
    [InlineData("<script>")]
    [InlineData("ａｂｃ")]
    public void Invalid_pseudo(string? pseudo) => Assert.Contains(RegistrationIssue.PseudoInvalid, new RegistrationPolicy().Validate(Input(pseudo: pseudo), Terms).Issues);

    [Theory]
    [InlineData("Admin")]
    [InlineData(" aDmIn ")]
    [InlineData("Reika")]
    [InlineData("moMO")]
    [InlineData("Satsuki")]
    [InlineData("AkibaQuizz")]
    [InlineData("SYSTEM")]
    public void Reserved_pseudo(string pseudo) => Assert.Contains(RegistrationIssue.PseudoReserved, new RegistrationPolicy().Validate(Input(pseudo: pseudo), Terms).Issues);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("no-email")]
    [InlineData("Admin <fan@example.test>")]
    [InlineData("fan@example.test\r\n")]
    [InlineData("fan @example.test")]
    public void Invalid_email(string? email) => Assert.Contains(RegistrationIssue.EmailInvalid, new RegistrationPolicy().Validate(Input(email: email), Terms).Issues);

    [Fact]
    public void Password_accepts_lowercase_spaces_and_long_values_without_composition_requirement()
    {
        var policy = new RegistrationPolicy();
        Assert.True(policy.Validate(Input(password: new string('a', 15)), Terms).IsValid);
        Assert.True(policy.Validate(Input(password: new string('a', 64)), Terms).IsValid);
        Assert.True(policy.Validate(Input(password: new string('a', 128)), Terms).IsValid);
        Assert.True(policy.Validate(Input(password: "  a long passphrase  "), Terms).IsValid);
        Assert.True(policy.Validate(Input(password: string.Concat(Enumerable.Repeat("🌸", 15))), Terms).IsValid);
        Assert.Contains(RegistrationIssue.PasswordLength, policy.Validate(Input(password: new string('a', 14)), Terms).Issues);
        Assert.Contains(RegistrationIssue.PasswordLength, policy.Validate(Input(password: new string('a', 129)), Terms).Issues);
        Assert.Contains(RegistrationIssue.PasswordLength, policy.Validate(Input(password: string.Concat(Enumerable.Repeat("🌸", 14))), Terms).Issues);
        Assert.Contains(RegistrationIssue.PasswordInvalid, policy.Validate(Input(password: GoodPassword + '\ud800'), Terms).Issues);
        Assert.Contains(RegistrationIssue.PasswordInvalid, policy.Validate(Input(password: GoodPassword + '\0'), Terms).Issues);
        Assert.DoesNotContain(GoodPassword, Input().ToString()!);
        Assert.DoesNotContain(GoodPassword, policy.Validate(Input(), Terms).ToString()!);
    }

    [Fact]
    public void Terms_must_be_accepted_and_match_current_server_version()
    {
        var policy = new RegistrationPolicy();
        Assert.Contains(RegistrationIssue.TermsNotAccepted, policy.Validate(Input(accept: false), Terms).Issues);
        Assert.Contains(RegistrationIssue.TermsVersionChanged, policy.Validate(Input(version: "old"), Terms).Issues);
        Assert.Contains(RegistrationIssue.TermsVersionChanged, policy.Validate(Input(version: null), Terms).Issues);
        Assert.Contains(RegistrationIssue.TermsUnavailable, policy.Validate(Input(), null).Issues);
    }

    [Fact]
    public async Task Invalid_input_performs_no_native_lookup()
    {
        var reader = new FakeReader();
        var service = new AccountRegistrationPreflight(new RegistrationPolicy(), reader);
        Assert.False((await service.CheckAsync(Input(accept: false), Terms)).IsValid);
        Assert.Equal(0, reader.Lookups);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task Duplicate_preflight_reports_one_generic_issue(bool nameTaken, bool emailTaken)
    {
        var reader = new FakeReader { NameTaken = nameTaken, EmailTaken = emailTaken };
        var service = new AccountRegistrationPreflight(new RegistrationPolicy(), reader);
        var result = await service.CheckAsync(Input(pseudo: " Fan_42 ", email: " Fan@example.test "), Terms);
        Assert.Equal(RegistrationIssue.IdentityUnavailable, Assert.Single(result.Issues));
        Assert.Equal(2, reader.Lookups);
        Assert.Equal("Fan_42", reader.Pseudo);
        Assert.Equal("Fan@example.test", reader.Email);
    }

    [Fact]
    public async Task Clean_preflight_is_advisory_only()
    {
        var reader = new FakeReader();
        Assert.True((await new AccountRegistrationPreflight(new RegistrationPolicy(), reader).CheckAsync(Input(), Terms)).IsValid);
        Assert.Equal(2, reader.Lookups);
    }

    private static ClaimsPrincipal Principal(string? id, string name = "oldAlias", string? authenticationType = "test")
    {
        var claims = new List<Claim> { new(ClaimTypes.Name, name) };
        if (id is not null) claims.Add(new Claim(ClaimTypes.NameIdentifier, id));
        return new ClaimsPrincipal(new ClaimsIdentity(claims, authenticationType));
    }

    [Fact]
    public async Task Same_permanent_id_after_pseudo_change()
    {
        var reader = new FakeReader { NativeId = "opaque-user-id" };
        var service = new AccountIdentityService(reader);
        Assert.Equal("opaque-user-id", await service.ResolveUserIdAsync(Principal("opaque-user-id")));
        Assert.Equal("opaque-user-id", await service.ResolveUserIdAsync(Principal("opaque-user-id", "newAlias")));
        Assert.Equal(2, reader.Lookups);
    }

    [Fact]
    public async Task Missing_anonymous_conflicting_or_secondary_claim_never_falls_back_to_name()
    {
        var reader = new FakeReader { NativeId = "opaque-user-id" };
        var service = new AccountIdentityService(reader);
        Assert.Null(await service.ResolveUserIdAsync(Principal(null)));
        Assert.Null(await service.ResolveUserIdAsync(Principal("opaque-user-id", authenticationType: null)));
        Assert.Null(await service.ResolveUserIdAsync(Principal(" ")));
        var multiple = Principal("opaque-user-id");
        ((ClaimsIdentity)multiple.Identity!).AddClaim(new Claim(ClaimTypes.NameIdentifier, "other"));
        Assert.Null(await service.ResolveUserIdAsync(multiple));
        var secondary = Principal(null);
        secondary.AddIdentity(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "opaque-user-id")]));
        Assert.Null(await service.ResolveUserIdAsync(secondary));
        Assert.Equal(0, reader.Lookups);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("different-id")]
    public async Task Nonexistent_or_mismatched_native_user_is_rejected(string? nativeId)
    {
        var service = new AccountIdentityService(new FakeReader { NativeId = nativeId });
        Assert.Null(await service.ResolveUserIdAsync(Principal("opaque-user-id")));
    }

    [Fact]
    public async Task Native_adapter_delegates_normalization_to_identity_and_never_writes()
    {
        using var store = new ReadOnlyStore();
        using var provider = new ServiceCollection().BuildServiceProvider();
        using var manager = new UserManager<IUser>(store, Options.Create(new IdentityOptions()),
            new PasswordHasher<IUser>(), Array.Empty<IUserValidator<IUser>>(), Array.Empty<IPasswordValidator<IUser>>(),
            new UpperInvariantLookupNormalizer(), new IdentityErrorDescriber(), provider, NullLogger<UserManager<IUser>>.Instance);
        var reader = new OrchardAccountReader(manager);
        Assert.True(await reader.IsPseudoTakenAsync("existing_fan"));
        Assert.True(await reader.IsEmailTakenAsync("Fan@example.test"));
        Assert.False(await reader.IsPseudoTakenAsync("different"));
        Assert.Equal("stable-id", await reader.FindStableIdAsync("stable-id"));
        Assert.Null(await reader.FindStableIdAsync("missing"));
        Assert.Equal(0, store.Writes);
    }

    private sealed class FakeReader : INativeAccountReader
    {
        public int Lookups { get; private set; }
        public bool NameTaken { get; init; }
        public bool EmailTaken { get; init; }
        public string? NativeId { get; init; }
        public string? Pseudo { get; private set; }
        public string? Email { get; private set; }
        public Task<string?> FindStableIdAsync(string id) { Lookups++; return Task.FromResult(NativeId); }
        public Task<bool> IsPseudoTakenAsync(string pseudo) { Lookups++; Pseudo = pseudo; return Task.FromResult(NameTaken); }
        public Task<bool> IsEmailTakenAsync(string email) { Lookups++; Email = email; return Task.FromResult(EmailTaken); }
    }

    private sealed class TestUser : IUser
    {
        public string UserName => "Existing_Fan";
    }

    private sealed class ReadOnlyStore : IUserStore<IUser>, IUserEmailStore<IUser>
    {
        private readonly IUser _user = new TestUser();
        public int Writes { get; private set; }
        private Exception ForbiddenWrite() { Writes++; return new InvalidOperationException("Unexpected write"); }
        public Task<IUser?> FindByIdAsync(string userId, CancellationToken ct) => Task.FromResult<IUser?>(userId == "stable-id" ? _user : null);
        public Task<IUser?> FindByNameAsync(string normalizedUserName, CancellationToken ct) => Task.FromResult<IUser?>(normalizedUserName == "EXISTING_FAN" ? _user : null);
        public Task<IUser?> FindByEmailAsync(string normalizedEmail, CancellationToken ct) => Task.FromResult<IUser?>(normalizedEmail == "FAN@EXAMPLE.TEST" ? _user : null);
        public Task<string> GetUserIdAsync(IUser user, CancellationToken ct) => Task.FromResult("stable-id");
        public Task<string?> GetUserNameAsync(IUser user, CancellationToken ct) => Task.FromResult<string?>(user.UserName);
        public Task<string?> GetNormalizedUserNameAsync(IUser user, CancellationToken ct) => Task.FromResult<string?>("EXISTING_FAN");
        public Task<string?> GetEmailAsync(IUser user, CancellationToken ct) => Task.FromResult<string?>("Fan@example.test");
        public Task<bool> GetEmailConfirmedAsync(IUser user, CancellationToken ct) => Task.FromResult(true);
        public Task<string?> GetNormalizedEmailAsync(IUser user, CancellationToken ct) => Task.FromResult<string?>("FAN@EXAMPLE.TEST");
        public Task<IdentityResult> CreateAsync(IUser user, CancellationToken ct) => throw ForbiddenWrite();
        public Task<IdentityResult> UpdateAsync(IUser user, CancellationToken ct) => throw ForbiddenWrite();
        public Task<IdentityResult> DeleteAsync(IUser user, CancellationToken ct) => throw ForbiddenWrite();
        public Task SetUserNameAsync(IUser user, string? name, CancellationToken ct) => throw ForbiddenWrite();
        public Task SetNormalizedUserNameAsync(IUser user, string? name, CancellationToken ct) => throw ForbiddenWrite();
        public Task SetEmailAsync(IUser user, string? email, CancellationToken ct) => throw ForbiddenWrite();
        public Task SetEmailConfirmedAsync(IUser user, bool confirmed, CancellationToken ct) => throw ForbiddenWrite();
        public Task SetNormalizedEmailAsync(IUser user, string? email, CancellationToken ct) => throw ForbiddenWrite();
        public void Dispose() { }
    }
}
