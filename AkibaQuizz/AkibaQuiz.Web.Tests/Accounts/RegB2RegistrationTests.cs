using System.Net;
using System.Reflection;
using System.Text.Json;
using AkibaQuiz.Api.Accounts;
using AkibaQuiz.Api.Accounts.Registration;
using AkibaQuiz.Api.Controllers;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using OrchardCore.Users.Models;
using RegistrationSettings = AkibaQuiz.Api.Accounts.Registration.RegistrationSettings;
using Xunit;

namespace AkibaQuiz.Web.Tests.Accounts;

public sealed class RegB2RegistrationTests
{
    private static RegistrationSettings Settings(string tenant = "Recette", Action<Dictionary<string, string>>? change = null)
    {
        var env = new Dictionary<string, string>
        {
            ["AKIBA_REG_B2_RECETTE_ENABLED"] = "true",
            ["AKIBA_REG_B2_TENANT"] = tenant,
            ["AKIBA_REG_B2_BASE_URL"] = "https://recette.example.test/quiz/",
            ["AKIBA_REG_B2_TERMS_URL"] = "https://recette.example.test/quiz/conditions",
            ["AKIBA_REG_B2_TERMS_VERSION"] = "recette-v1"
        };
        change?.Invoke(env);
        return RegistrationSettings.Create(tenant, key => env.GetValueOrDefault(key));
    }

    private static User NewPending()
    {
        var user = PendingRegistration.BuildUser(new RegistrationInput
        {
            Pseudo = "Sample_Fan", Email = "fan@example.test", Password = "not stored by BuildUser",
            TermsAccepted = true, DisplayedTermsVersion = "recette-v1"
        }, "recette-v1", DateTimeOffset.UtcNow);
        user.UserId = "opaque-user-id";
        user.SecurityStamp = "native-security-stamp-test";
        return user;
    }

    [Fact]
    public void Registration_is_closed_without_explicit_configuration()
    {
        Assert.False(RegistrationSettings.Create("Recette", _ => null).Enabled);
        Assert.False(Settings(change: d => d["AKIBA_REG_B2_RECETTE_ENABLED"] = "false").Enabled);
        Assert.False(Settings(change: d => d["AKIBA_REG_B2_TENANT"] = "Default").Enabled);
        Assert.False(Settings(change: d => d.Remove("AKIBA_REG_B2_TERMS_VERSION")).Enabled);
        Assert.True(Settings().Enabled);
    }

    [Theory]
    [InlineData("http://recette.example.test/quiz/")]
    [InlineData("https://user:pass@recette.example.test/quiz/")]
    [InlineData("https://recette.example.test/quiz/?x=1")]
    [InlineData("javascript:alert(1)")]
    public void Invalid_base_url_closes_registration(string origin) =>
        Assert.False(Settings(change: d => d["AKIBA_REG_B2_BASE_URL"] = origin).Enabled);

    [Fact]
    public void Loopback_http_requires_explicit_opt_in_and_matching_terms_origin()
    {
        void Local(Dictionary<string,string> d)
        {
            d["AKIBA_REG_B2_BASE_URL"] = "http://localhost:8092/";
            d["AKIBA_REG_B2_TERMS_URL"] = "http://localhost:8092/conditions";
        }
        Assert.False(Settings(change: Local).Enabled);
        Assert.True(Settings(change: d => { Local(d); d["AKIBA_REG_B2_ALLOW_LOOPBACK_HTTP"] = "true"; }).Enabled);
        Assert.False(Settings(change: d => d["AKIBA_REG_B2_TERMS_URL"] = "https://different.example.test/conditions").Enabled);
    }

    [Fact]
    public void Pending_native_user_is_disabled_locked_unconfirmed_unprivileged_and_records_terms()
    {
        var user = NewPending();
        Assert.False(user.IsEnabled);
        Assert.False(user.EmailConfirmed);
        Assert.True(user.IsLockoutEnabled);
        Assert.True(user.LockoutEndUtc > DateTime.UtcNow);
        Assert.Empty(user.RoleNames);
        Assert.Null(user.PasswordHash);
        Assert.DoesNotContain("not stored by BuildUser", user.Properties.ToJsonString());
        Assert.Contains("recette-v1", user.Properties.ToJsonString());
        Assert.True(PendingRegistration.TryGet(user, out var payload));
        Assert.Equal(user.UserId, payload!.UserId);
        Assert.DoesNotContain(payload.Email, payload.ToString());
        Assert.DoesNotContain(payload.SecurityStamp, payload.ToString());
        Assert.False(PermanentAccountLoginGuard.AllowsLogin(user));
    }

    [Fact]
    public void Resend_rotates_nonce_preserves_acceptance_and_rejects_replay_after_activation()
    {
        var user = NewPending();
        var before = user.Properties[PendingRegistration.PropertyKey]!["acceptedUtc"]!.GetValue<string>();
        Assert.True(PendingRegistration.TryGet(user, out var initial));
        Assert.False(PendingRegistration.Rotate(user, DateTimeOffset.UtcNow));
        Assert.True(PendingRegistration.Rotate(user, DateTimeOffset.UtcNow.AddMinutes(2)));
        Assert.True(PendingRegistration.TryGet(user, out var newer));
        Assert.NotEqual(initial, newer);
        Assert.Equal(before, user.Properties[PendingRegistration.PropertyKey]!["acceptedUtc"]!.GetValue<string>());
        PendingRegistration.MarkActivated(user, DateTimeOffset.UtcNow);
        user.IsEnabled = true; user.EmailConfirmed = true;
        user.RoleNames.Add(AccountFeature.StandardRole);
        Assert.False(PendingRegistration.TryGet(user, out _));
        Assert.False(PendingRegistration.Rotate(user, DateTimeOffset.UtcNow.AddMinutes(3)));
        Assert.True(PermanentAccountLoginGuard.AllowsLogin(user));
        user.IsEnabled = false;
        Assert.False(PermanentAccountLoginGuard.AllowsLogin(user));
        Assert.False(PendingRegistration.TryGet(user, out _));
    }

    [Fact]
    public void Native_legacy_user_is_not_migrated_or_restricted_by_new_guard()
    {
        var legacy = new User { UserId = "legacy-id", UserName = "admin", IsEnabled = false, EmailConfirmed = false };
        Assert.True(PermanentAccountLoginGuard.AllowsLogin(legacy)); // Native login rules still apply.
        Assert.False(PendingRegistration.TryGet(legacy, out _));
        Assert.False(PendingRegistration.Rotate(legacy, DateTimeOffset.UtcNow));
    }

    [Fact]
    public void Already_enabled_role_bearing_or_confirmed_pending_user_is_never_activated_implicitly()
    {
        var roleBearing = NewPending(); roleBearing.RoleNames.Add("Administrator");
        Assert.False(PendingRegistration.TryGet(roleBearing, out _));
        var enabled = NewPending(); enabled.IsEnabled = true;
        Assert.False(PendingRegistration.TryGet(enabled, out _));
        Assert.False(PermanentAccountLoginGuard.AllowsLogin(enabled));
        var confirmed = NewPending(); confirmed.EmailConfirmed = true;
        Assert.False(PendingRegistration.TryGet(confirmed, out _));
    }

    [Fact]
    public void Protected_token_round_trips_and_rejects_other_tenant_and_tampering()
    {
        var provider = new EphemeralDataProtectionProvider();
        var codec = new ConfirmationTokenCodec(provider, Settings());
        Assert.True(PendingRegistration.TryGet(NewPending(), out var payload));
        var token = codec.Create(payload!);
        Assert.True(codec.TryRead(token, out var decoded));
        Assert.Equal(payload, decoded);
        Assert.False(codec.TryRead("x" + token, out _));
        Assert.False(new ConfirmationTokenCodec(provider, Settings("OtherTenant")).TryRead(token, out _));
        Assert.False(codec.TryRead(new string('a', 4097), out _));
        Assert.Equal(TimeSpan.FromHours(24), ConfirmationTokenCodec.Lifetime);
    }

    [Fact]
    public void Expired_token_is_rejected()
    {
        var provider = new EphemeralDataProtectionProvider();
        var codec = new ConfirmationTokenCodec(provider, Settings());
        Assert.True(PendingRegistration.TryGet(NewPending(), out var payload));
        var protector = provider.CreateProtector("AkibaQuiz.Accounts.Registration.v1").CreateProtector("Recette").ToTimeLimitedDataProtector();
        var expired = protector.Protect(JsonSerializer.Serialize(payload), DateTimeOffset.UtcNow.AddMinutes(-1));
        Assert.False(codec.TryRead(expired, out _));
    }

    [Fact]
    public void Confirmation_link_uses_trusted_tenant_base_and_fragment_not_query()
    {
        var codec = new ConfirmationTokenCodec(new EphemeralDataProtectionProvider(), Settings());
        Assert.True(PendingRegistration.TryGet(NewPending(), out var payload));
        var uri = new Uri(codec.Link(payload!));
        Assert.Equal("recette.example.test", uri.Host);
        Assert.Equal("/quiz/compte/activation", uri.AbsolutePath);
        Assert.Empty(uri.Query);
        Assert.StartsWith("#code=", uri.Fragment);
        Assert.True(codec.TryRead(Uri.UnescapeDataString(uri.Fragment[6..]), out var decoded));
        Assert.Equal(payload, decoded);
    }

    [Fact]
    public void Throttle_bounds_per_ip_and_resets_window()
    {
        var limiter = new RegistrationThrottle(); var now = DateTimeOffset.UtcNow; var ip = IPAddress.Loopback;
        for (var i = 0; i < 12; i++) Assert.True(limiter.TryConsume(ip, now));
        Assert.False(limiter.TryConsume(ip, now));
        Assert.True(limiter.TryConsume(IPAddress.Parse("192.0.2.1"), now));
        Assert.True(limiter.TryConsume(ip, now.AddMinutes(10)));
    }

    [Fact]
    public void SQLite_index_definition_matches_catalog_and_rejects_duplicate_values()
    {
        using var db = new SqliteConnection("Data Source=:memory:"); db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "CREATE TABLE UserIndex (NormalizedUserName TEXT, NormalizedEmail TEXT)"; cmd.ExecuteNonQuery();
        foreach (var column in new[] { "NormalizedUserName", "NormalizedEmail" })
        {
            var sql = SqliteIdentityUniqueness.ExpectedSql("UserIndex", column);
            cmd.CommandText = sql; cmd.ExecuteNonQuery();
            cmd.CommandText = $"SELECT sql FROM sqlite_master WHERE name='{SqliteIdentityUniqueness.IndexName("UserIndex", column)}'";
            Assert.Equal(sql, cmd.ExecuteScalar());
        }
        cmd.CommandText = "INSERT INTO UserIndex VALUES('NAME','EMAIL')"; cmd.ExecuteNonQuery();
        cmd.CommandText = "INSERT INTO UserIndex VALUES('NAME','OTHER')"; Assert.Throws<SqliteException>(() => cmd.ExecuteNonQuery());
        cmd.CommandText = "INSERT INTO UserIndex VALUES('OTHER','EMAIL')"; Assert.Throws<SqliteException>(() => cmd.ExecuteNonQuery());
    }

    [Fact]
    public void All_public_writes_require_post_and_antiforgery_and_feature_is_separate()
    {
        var type = typeof(PermanentRegistrationController);
        Assert.Equal(RegistrationFeature.Id, type.GetCustomAttribute<OrchardCore.Modules.FeatureAttribute>()!.FeatureName);
        foreach (var method in new[] { nameof(PermanentRegistrationController.RegisterPost), nameof(PermanentRegistrationController.Resend), nameof(PermanentRegistrationController.ConfirmPost) })
        {
            var info = type.GetMethod(method)!;
            Assert.NotNull(info.GetCustomAttribute<HttpPostAttribute>());
            Assert.NotNull(info.GetCustomAttribute<ValidateAntiForgeryTokenAttribute>());
        }
        Assert.NotNull(type.GetMethod(nameof(PermanentRegistrationController.Confirm))!.GetCustomAttribute<HttpGetAttribute>());
        Assert.Single(type.GetMethod(nameof(PermanentRegistrationController.Confirm))!.GetParameters());
        var features = type.Assembly.GetCustomAttributes<OrchardCore.Modules.Manifest.FeatureAttribute>();
        var registration = Assert.Single(features.Where(f => f.Id == RegistrationFeature.Id));
        Assert.Contains(AccountFeature.Id, registration.Dependencies);
        Assert.Contains("OrchardCore.Email", registration.Dependencies);
        Assert.DoesNotContain("OrchardCore.Users.Registration", registration.Dependencies);
    }
}
