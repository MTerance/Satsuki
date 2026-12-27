using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using OrchardCore.Modules;

namespace AkibaQuiz.Api.Accounts.Registration;

/// <summary>Separate purpose/tenant, protected and time-limited, not a native reset/confirmation token.</summary>
[Feature(RegistrationFeature.Id)]
public sealed class ConfirmationTokenCodec
{
    private readonly ITimeLimitedDataProtector _protector;
    private readonly RegistrationSettings _settings;
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(24);
    internal const string Purpose = "AkibaQuiz.Accounts.Registration.v1";
    public ConfirmationTokenCodec(IDataProtectionProvider provider, RegistrationSettings settings)
    {
        _settings = settings;
        _protector = provider.CreateProtector(Purpose).CreateProtector(settings.Tenant).ToTimeLimitedDataProtector();
    }
    public string Create(ConfirmationPayload payload) => _protector.Protect(JsonSerializer.Serialize(payload), Lifetime);
    public bool TryRead(string? token, out ConfirmationPayload? payload)
    {
        payload = null;
        if (string.IsNullOrWhiteSpace(token) || token.Length > 4096) return false;
        try
        {
            var json = _protector.Unprotect(token, out _);
            payload = JsonSerializer.Deserialize<ConfirmationPayload>(json);
            return payload is not null && !string.IsNullOrWhiteSpace(payload.UserId) &&
                !string.IsNullOrWhiteSpace(payload.Email) && !string.IsNullOrWhiteSpace(payload.SecurityStamp) &&
                payload.Nonce is { Length: 64 };
        }
        catch (Exception e) when (e is CryptographicException or JsonException or FormatException or ArgumentException)
        { return false; }
    }
    public string Link(ConfirmationPayload payload)
    {
        if (!_settings.Enabled || _settings.BaseUri is null) throw new InvalidOperationException("Registration closed.");
        // Never derive the origin from the request Host header.
        return new Uri(_settings.BaseUri, "compte/activation").AbsoluteUri + "#code=" + Uri.EscapeDataString(Create(payload));
    }
}
