namespace AkibaQuiz.Api.Accounts.Registration;

public static class RegistrationFeature
{
    public const string Id = "AkibaQuiz.Accounts.Registration";
}

/// <summary>Configuration de recette explicite, indépendante des recettes de déploiement.</summary>
public sealed class RegistrationSettings
{
    private RegistrationSettings() { }
    public bool Enabled { get; private init; }
    public string Tenant { get; private init; } = "";
    public Uri? BaseUri { get; private init; }
    public Uri? TermsUri { get; private init; }
    public string TermsVersion { get; private init; } = "";

    public static RegistrationSettings FromEnvironment(string tenant) => Create(tenant, Environment.GetEnvironmentVariable);

    public static RegistrationSettings Create(string tenant, Func<string, string?> get)
    {
        var closed = new RegistrationSettings { Tenant = tenant };
        if (!string.Equals(get("AKIBA_REG_B2_RECETTE_ENABLED"), "true", StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(get("AKIBA_REG_B2_TENANT"), tenant, StringComparison.Ordinal) || string.IsNullOrWhiteSpace(tenant))
            return closed;
        var loopbackAllowed = string.Equals(get("AKIBA_REG_B2_ALLOW_LOOPBACK_HTTP"), "true", StringComparison.OrdinalIgnoreCase);
        if (!TryUrl(get("AKIBA_REG_B2_BASE_URL"), loopbackAllowed, out var origin) ||
            !TryUrl(get("AKIBA_REG_B2_TERMS_URL"), loopbackAllowed, out var terms) ||
            !string.Equals(origin!.GetLeftPart(UriPartial.Authority), terms!.GetLeftPart(UriPartial.Authority), StringComparison.OrdinalIgnoreCase))
            return closed;
        var version = get("AKIBA_REG_B2_TERMS_VERSION");
        if (string.IsNullOrWhiteSpace(version) || version.Length > 80 || version.Any(c => char.IsControl(c) || char.IsWhiteSpace(c)))
            return closed;
        // Tenant URL can include PathBase; force a final slash for relative links.
        return new RegistrationSettings
        {
            Enabled = true, Tenant = tenant,
            BaseUri = new Uri(origin.AbsoluteUri.TrimEnd('/') + "/"),
            TermsUri = terms, TermsVersion = version
        };
    }

    private static bool TryUrl(string? value, bool allowLoopback, out Uri? uri)
    {
        if (Uri.TryCreate(value, UriKind.Absolute, out uri) &&
            (uri.Scheme == Uri.UriSchemeHttps || (allowLoopback && uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback)) &&
            string.IsNullOrEmpty(uri.UserInfo) && string.IsNullOrEmpty(uri.Fragment) && string.IsNullOrEmpty(uri.Query))
            return true;
        uri = null;
        return false;
    }
}
