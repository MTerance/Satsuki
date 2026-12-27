using System.Security.Cryptography;
using System.Globalization;
using System.Text.Json.Nodes;
using OrchardCore.Users.Models;

namespace AkibaQuiz.Api.Accounts.Registration;

public sealed record ConfirmationPayload(string UserId, string Email, string SecurityStamp, string Nonce)
{
    public override string ToString() => nameof(ConfirmationPayload);
}

/// <summary>Versioned lifecycle and legal acceptance metadata on the native user document.</summary>
public static class PendingRegistration
{
    public const string PropertyKey = "AkibaAccountRegistration";
    public const string Pending = "PendingEmail";
    public const string Active = "Active";
    public static readonly TimeSpan ResendCooldown = TimeSpan.FromMinutes(1);
    public static string NewNonce() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32));

    public static User BuildUser(RegistrationInput input, string trustedTermsVersion, DateTimeOffset now)
    {
        var user = new User
        {
            UserName = RegistrationPolicy.TrimPseudo(input.Pseudo), Email = RegistrationPolicy.TrimEmail(input.Email),
            EmailConfirmed = false, IsEnabled = false, IsLockoutEnabled = true,
            // Defense in depth: no local sign-in before the explicit activation.
            // This pending hold is not the normal 15-minute failure lockout.
            LockoutEndUtc = now.UtcDateTime.AddYears(10)
        };
        user.Properties[PropertyKey] = new JsonObject
        {
            ["schemaVersion"] = 1,
            ["origin"] = "SelfRegistration",
            ["state"] = Pending,
            ["termsVersion"] = trustedTermsVersion,
            ["acceptedUtc"] = now.UtcDateTime.ToString("O"),
            ["lastLinkRequestUtc"] = now.UtcDateTime.ToString("O"),
            ["nonce"] = NewNonce()
        };
        return user;
    }

    public static bool TryGet(User? user, out ConfirmationPayload? payload)
    {
        payload = null;
        if (user is null || user.IsEnabled || user.EmailConfirmed || user.RoleNames.Count != 0 ||
            string.IsNullOrWhiteSpace(user.UserId) || string.IsNullOrWhiteSpace(user.Email) ||
            string.IsNullOrWhiteSpace(user.SecurityStamp) || user.Properties[PropertyKey] is not JsonObject meta ||
            Value(meta, "state") != Pending || Value(meta, "origin") != "SelfRegistration" ||
            string.IsNullOrWhiteSpace(Value(meta, "termsVersion")) || string.IsNullOrWhiteSpace(Value(meta, "acceptedUtc")))
            return false;
        var nonce = Value(meta, "nonce");
        if (nonce is null || nonce.Length != 64 || !nonce.All(Uri.IsHexDigit)) return false;
        payload = new ConfirmationPayload(user.UserId, user.Email, user.SecurityStamp, nonce);
        return true;
    }

    public static bool Rotate(User user, DateTimeOffset now)
    {
        if (!TryGet(user, out _)) return false;
        var meta = (JsonObject)user.Properties[PropertyKey]!;
        if (!DateTimeOffset.TryParse(Value(meta, "lastLinkRequestUtc"), CultureInfo.InvariantCulture, DateTimeStyles.None, out var previous) ||
            now < previous || now - previous < ResendCooldown) return false;
        meta["nonce"] = NewNonce();
        meta["lastLinkRequestUtc"] = now.UtcDateTime.ToString("O");
        return true;
    }

    public static void MarkActivated(User user, DateTimeOffset now)
    {
        var meta = (JsonObject)user.Properties[PropertyKey]!;
        meta["state"] = Active;
        meta["activatedUtc"] = now.UtcDateTime.ToString("O");
        meta.Remove("nonce");
    }

    private static string? Value(JsonObject obj, string key) =>
        obj[key] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
}
