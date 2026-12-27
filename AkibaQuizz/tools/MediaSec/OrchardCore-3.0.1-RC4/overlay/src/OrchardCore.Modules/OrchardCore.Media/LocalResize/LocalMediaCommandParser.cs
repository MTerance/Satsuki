using System.Collections.ObjectModel;
using System.Globalization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using OrchardCore.Media.Core.Processing;
using OrchardCore.Media.Processing;

namespace OrchardCore.Media.LocalResize;

internal sealed class MediaTokenCommands : KeyedCollection<string, KeyValuePair<string, string>>
{
    protected override string GetKeyForItem(KeyValuePair<string, string> item) => item.Key;
}

internal sealed class LocalMediaCommandParser
{
    private readonly IMediaTokenService _tokens;
    private readonly MediaOptions _options;

    public LocalMediaCommandParser(IMediaTokenService tokens, IOptions<MediaOptions> options)
    {
        _tokens = tokens;
        _options = options.Value;
    }

    internal ImageProcessingCommands Parse(IQueryCollection query, string sourceExtension)
    {
        var raw = new MediaTokenCommands();
        foreach (var item in query)
        {
            if (!MediaTokenService.IsKnown(item.Key)) { continue; }
            if (item.Value.Count != 1 || string.IsNullOrEmpty(item.Value[0]) || item.Value[0].Length > 128)
            {
                return null;
            }
            var key = item.Key.ToLowerInvariant();
            if (raw.Contains(key)) { return null; }
            raw.Add(new(key, item.Value[0]));
        }
        if (raw.Count == 0 || query["token"].Count > 1) { return null; }

        var token = query["token"].ToString();
        bool signed = false;
        // Only a new valid token authorizes arbitrary bounded sizes/focal/background.
        // Old tokens are treated exactly like unsigned queries (public sizes only).
        if (_options.UseTokenizedQueryString && token.StartsWith(MediaTokenService.Prefix, StringComparison.Ordinal))
        {
            if (!_tokens.TryValidateToken(raw, token)) { return null; }
            signed = true;
        }

        string Get(string name) => raw.TryGetValue(name, out var item) ? item.Value : null;
        bool TryDimension(string name, out int? number)
        {
            number = null;
            var value = Get(name);
            if (value is null) { return true; }
            if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed)
                || parsed <= 0 || parsed > AkibaQuiz.MediaSec2.BoundedImageProcessingEngine.MaxOutputAxis
                || (!signed && !(_options.SupportedSizes?.Contains(parsed) ?? false)))
            {
                return false;
            }
            number = parsed;
            return true;
        }

        if (!TryDimension("width", out var w) || !TryDimension("height", out var h)) { return null; }
        var format = ParseFormat(Get("format") ?? sourceExtension.TrimStart('.'));
        if (format == Format.Undefined) { return null; }

        var mode = Get("rmode")?.ToLowerInvariant() switch
        {
            null or "max" => ResizeMode.Max,
            "crop" => ResizeMode.Crop,
            "pad" => ResizeMode.Pad,
            "boxpad" => ResizeMode.BoxPad,
            "min" => ResizeMode.Min,
            "stretch" => ResizeMode.Stretch,
            _ => ResizeMode.Undefined,
        };
        if (mode == ResizeMode.Undefined) { return null; }

        int? quality = null;
        if (Get("quality") is string q)
        {
            if (!int.TryParse(q, NumberStyles.None, CultureInfo.InvariantCulture, out int number) || number < 1 || number > 100)
            {
                return null;
            }
            // Prevent unsigned requests creating 100 separate cached variants per image.
            quality = signed ? number : 85;
        }
        if (!w.HasValue && !h.HasValue && Get("format") is null && Get("quality") is null) { return null; }

        var autoOrient = true;
        if (Get("autoorient") is string a && !bool.TryParse(a, out autoOrient)) { return null; }
        float? x = null, y = null;
        if (signed && Get("rxy") is string xy)
        {
            var parts = xy.Split(',');
            if (parts.Length != 2 || !float.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var px)
                || !float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var py)
                || !float.IsFinite(px) || !float.IsFinite(py) || px < 0 || px > 1 || py < 0 || py > 1)
            {
                return null;
            }
            x = px; y = py;
        }
        var color = signed ? Get("bgcolor") : null;
        if (color is not null)
        {
            var hex = color.TrimStart('#');
            if (hex.Length is not (3 or 4 or 6 or 8) || !hex.All(char.IsAsciiHexDigit)) { return null; }
            color = hex.ToLowerInvariant();
        }
        return new ImageProcessingCommands
        {
            Width = w, Height = h, Format = format, ResizeMode = mode, Quality = quality,
            FocalPointX = x, FocalPointY = y, BackgroundColor = color, AutoOrient = autoOrient,
        };
    }

    private static Format ParseFormat(string value) => value.ToLowerInvariant() switch
    {
        "jpg" or "jpeg" => Format.Jpg,
        "png" => Format.Png,
        "gif" => Format.Gif,
        "webp" => Format.WebP,
        _ => Format.Undefined,
    };
}
