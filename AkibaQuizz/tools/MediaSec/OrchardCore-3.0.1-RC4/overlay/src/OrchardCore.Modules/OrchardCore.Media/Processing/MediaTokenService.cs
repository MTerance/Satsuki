using System.Collections.ObjectModel;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;
using OrchardCore.Media.Models;

namespace OrchardCore.Media.Processing;

// The public IMediaTokenService contract and original tenant key are retained.
// V2 signs names and values with unambiguous canonical framing; v1 URLs never
// receive privileged transformations. No per-request token memory cache.
public class MediaTokenService : IMediaTokenService
{
    internal const string Prefix = "v2.";
    private static readonly HashSet<string> _known = new(StringComparer.OrdinalIgnoreCase)
    {
        MediaCommands.WidthCommand, MediaCommands.HeightCommand, MediaCommands.ResizeModeCommand,
        MediaCommands.ResizeFocalPointCommand, MediaCommands.FormatCommand,
        MediaCommands.BackgroundColorCommand, MediaCommands.QualityCommand, MediaCommands.AutoOrientCommand,
    };
    private readonly byte[] _hashKey;

    public MediaTokenService(IOptions<MediaTokenOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _hashKey = options.Value.HashKey?.ToArray();
    }

    internal static bool IsKnown(string key) => _known.Contains(key);

    public string AddTokenToPath(string path)
    {
        if (string.IsNullOrEmpty(path) || _hashKey is null || _hashKey.Length < 16) { return path; }
        var fragmentIndex = path.IndexOf('#');
        var fragment = fragmentIndex < 0 ? "" : path[fragmentIndex..];
        var url = fragmentIndex < 0 ? path : path[..fragmentIndex];
        var queryIndex = url.IndexOf('?');
        if (queryIndex < 0) { return path; }
        var query = QueryHelpers.ParseQuery(url[queryIndex..]);
        var commands = new List<KeyValuePair<string, string>>();
        var parameters = new List<KeyValuePair<string, string>>();
        foreach (var item in query)
        {
            if (string.Equals(item.Key, "token", StringComparison.OrdinalIgnoreCase)) { continue; }
            if (IsKnown(item.Key))
            {
                if (item.Value.Count != 1 || string.IsNullOrEmpty(item.Value[0]) || item.Value[0].Length > 128)
                {
                    return path;
                }
                commands.Add(new(item.Key.ToLowerInvariant(), item.Value[0]));
            }
            foreach (var value in item.Value)
            {
                parameters.Add(new(item.Key, value));
            }
        }
        if (commands.Count == 0) { return path; }
        parameters.Add(new("token", Prefix + WebEncoders.Base64UrlEncode(Sign(commands))));
        return QueryHelpers.AddQueryString(url[..queryIndex], parameters) + fragment;
    }

    public bool TryValidateToken(KeyedCollection<string, KeyValuePair<string, string>> commands, string token)
    {
        if (_hashKey is null || _hashKey.Length < 16 || commands is null || commands.Count == 0 || commands.Count > 8 ||
            token is null || !token.StartsWith(Prefix, StringComparison.Ordinal) || token.Length != Prefix.Length + 43)
        {
            return false;
        }
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in commands)
        {
            if (!IsKnown(item.Key) || !seen.Add(item.Key) || string.IsNullOrEmpty(item.Value) || item.Value.Length > 128)
            {
                return false;
            }
        }
        try
        {
            var supplied = WebEncoders.Base64UrlDecode(token[Prefix.Length..]);
            return supplied.Length == 32 && CryptographicOperations.FixedTimeEquals(Sign(commands), supplied);
        }
        catch (FormatException) { return false; }
    }

    private byte[] Sign(IEnumerable<KeyValuePair<string, string>> commands)
    {
        var canonical = commands.Select(x => new[] { x.Key.ToLowerInvariant(), x.Value })
            .OrderBy(x => x[0], StringComparer.Ordinal).ToArray();
        // Domain separation, version and both key/value encoded without delimiter ambiguity.
        var payload = JsonSerializer.SerializeToUtf8Bytes(new { Purpose = "AQS-Orchard-Media-V2", Commands = canonical });
        return HMACSHA256.HashData(_hashKey, payload);
    }
}
