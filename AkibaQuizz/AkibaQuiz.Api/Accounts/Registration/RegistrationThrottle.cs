using System.Net;
using OrchardCore.Modules;

namespace AkibaQuiz.Api.Accounts.Registration;

// Bounded, per-instance pilot throttle. No untrusted X-Forwarded-For parsing.
// A reverse proxy must enforce its own limits before production opening.
[Feature(RegistrationFeature.Id)]
public sealed class RegistrationThrottle
{
    private readonly object _sync = new();
    private readonly Dictionary<string, int> _counts = new(StringComparer.Ordinal);
    private DateTimeOffset _windowStart = DateTimeOffset.MinValue;
    private int _total;
    public bool TryConsume(IPAddress? remoteAddress, DateTimeOffset now)
    {
        var key = remoteAddress?.MapToIPv6().ToString() ?? "unknown";
        lock (_sync)
        {
            if (now >= _windowStart.AddMinutes(10))
            {
                _windowStart = now; _counts.Clear(); _total = 0;
            }
            var count = _counts.GetValueOrDefault(key);
            if (_total >= 240 || count >= 12) return false;
            _counts[key] = count + 1; _total++;
            return true;
        }
    }
}
