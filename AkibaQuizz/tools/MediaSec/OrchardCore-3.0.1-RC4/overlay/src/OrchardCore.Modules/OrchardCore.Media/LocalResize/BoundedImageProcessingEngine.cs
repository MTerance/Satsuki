#nullable enable
using NetVips;
using OrchardCore.Media;
using OrchardCore.Media.Core.Processing;
using OrchardCore.Media.NetVips.Services;
using OrchardCore.Media.Processing;

namespace AkibaQuiz.MediaSec2;

// Prototype qualification boundary; no HTTP/file paths or untrusted uploads.
// These limits are lab proposals, not the production MediaOptions policy.
internal sealed class BoundedImageProcessingEngine : IImageProcessingEngine
{
    internal const int MaxEncodedBytes = 16 * 1024 * 1024;
    internal const int MaxSourceAxis = 8192;
    internal const long MaxSourcePixels = 32_000_000;
    internal const int MaxOutputAxis = 4096;
    internal const long MaxOutputPixels = 16_000_000;

    private readonly VipsImageProcessingEngine _engine = new();
    private readonly SemaphoreSlim _gate = new(2, 2);

    public async Task<ImageProcessingResult> ProcessAsync(
        Stream input, ImageProcessingCommands commands, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(commands);
        cancellationToken.ThrowIfCancellationRequested();
        // Copy values before any await. The engine is not exposed as an HTTP endpoint.
        var request = new ImageProcessingCommands
        {
            Width = commands.Width,
            Height = commands.Height,
            Format = commands.Format,
            ResizeMode = commands.ResizeMode,
            Quality = commands.Quality,
            BackgroundColor = commands.BackgroundColor,
            FocalPointX = commands.FocalPointX,
            FocalPointY = commands.FocalPointY,
            AutoOrient = commands.AutoOrient,
        };
        ValidateRequest(request);

        await _gate.WaitAsync(cancellationToken);
        try
        {
            byte[] data = await ReadLimitedAsync(input, cancellationToken);
            if (!HasRasterSignature(data))
            {
                throw new InvalidDataException("Signature raster non prise en charge.");
            }

            // Probe the header before pixel processing. No PDF/SVG/TIFF or external resources.
            // A native decoder is not a security sandbox; use synthetic fixtures only here.
            using (var probe = Image.NewFromBuffer(data, access: Enums.Access.Sequential))
            {
                int w = probe.Width, h = probe.Height;
                CheckGeometry(w, h, MaxSourceAxis, MaxSourcePixels, "Source");
                var fields = probe.GetFields();
                if (Array.IndexOf(fields, "n-pages") >= 0
                    && Convert.ToInt32(probe.Get("n-pages")) > 1)
                {
                    throw new InvalidDataException("Image multipage/animée hors périmètre prototype.");
                }
                if (request.AutoOrient && Array.IndexOf(fields, "orientation") >= 0
                    && Convert.ToInt32(probe.Get("orientation")) is >= 5 and <= 8)
                {
                    (w, h) = (h, w);
                }
                ValidateTargetGeometry(w, h, request);
            }

            using var source = new MemoryStream(data, writable: false);
            var result = await _engine.ProcessAsync(source, request, cancellationToken);
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (result.Output is null || !result.Output.CanSeek
                    || result.Output.Length <= 0 || result.Output.Length > MaxEncodedBytes
                    || result.ContentType != MediaResizingConstants.FormatToContentType(request.Format))
                {
                    throw new InvalidDataException("Résultat hors limites du prototype.");
                }
                result.Output.Position = 0;
                return result; // caller owns result, input is never disposed by this class
            }
            catch
            {
                result.Dispose();
                throw;
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    private static void ValidateRequest(ImageProcessingCommands c)
    {
        if ((c.Width.HasValue && (c.Width.Value <= 0 || c.Width.Value > MaxOutputAxis))
            || (c.Height.HasValue && (c.Height.Value <= 0 || c.Height.Value > MaxOutputAxis)))
        {
            throw new ArgumentOutOfRangeException(nameof(c), "Dimensions demandées hors limites.");
        }
        if (!Enum.IsDefined(c.ResizeMode)
            || c.Format is not (Format.Undefined or Format.Jpg or Format.Png or Format.WebP or Format.Gif))
        {
            throw new ArgumentException("Mode ou format de sortie non pris en charge.", nameof(c));
        }
        if (c.Quality.HasValue && (c.Quality.Value < 1 || c.Quality.Value > 100)
            || !GoodFocal(c.FocalPointX) || !GoodFocal(c.FocalPointY))
        {
            throw new ArgumentException("Qualité ou point focal hors limites.", nameof(c));
        }
        if (!string.IsNullOrEmpty(c.BackgroundColor))
        {
            string hex = c.BackgroundColor.StartsWith('#') ? c.BackgroundColor[1..] : c.BackgroundColor;
            if (hex.Length is not (3 or 4 or 6 or 8) || !hex.All(char.IsAsciiHexDigit))
            {
                throw new ArgumentException("Couleur de remplissage non valide.", nameof(c));
            }
        }
    }

    private static bool GoodFocal(float? f)
        => !f.HasValue || (float.IsFinite(f.Value) && f.Value >= 0 && f.Value <= 1);

    private static void ValidateTargetGeometry(int w, int h, ImageProcessingCommands c)
    {
        double dw = c.Width ?? w, dh = c.Height ?? h;
        if (!c.Width.HasValue && !c.Height.HasValue)
        {
            CheckGeometry(w, h, MaxOutputAxis, MaxOutputPixels, "Sortie sans redimensionnement");
            return;
        }

        if (c.ResizeMode == ResizeMode.Crop)
        {
            // The upstream focal/single-axis crop can scale to a large intermediate canvas.
            // Bound it before native resampling, including very elongated images.
            var cover = Math.Max(dw / w, dh / h);
            CheckGeometry(Math.Max(1, Math.Ceiling(w * cover)), Math.Max(1, Math.Ceiling(h * cover)),
                MaxSourceAxis, MaxSourcePixels, "Intermédiaire crop");
            CheckGeometry(dw, dh, MaxOutputAxis, MaxOutputPixels, "Crop");
            return;
        }
        if (c.ResizeMode == ResizeMode.Stretch)
        {
            CheckGeometry(dw, dh, MaxOutputAxis, MaxOutputPixels, "Stretch");
            return;
        }

        var ratio = Math.Min(1.0, Math.Min(c.Width.HasValue ? dw / w : 1.0,
            c.Height.HasValue ? dh / h : 1.0));
        var tw = Math.Max(1, Math.Ceiling(w * ratio));
        var th = Math.Max(1, Math.Ceiling(h * ratio));
        if (c.ResizeMode is ResizeMode.Pad or ResizeMode.BoxPad)
        {
            tw = c.Width ?? (int)tw;
            th = c.Height ?? (int)th;
        }
        CheckGeometry(tw, th, MaxOutputAxis, MaxOutputPixels, "Sortie");
    }

    private static void CheckGeometry(double width, double height, int maxAxis, long maxPixels, string label)
    {
        if (width <= 0 || height <= 0 || width > maxAxis || height > maxAxis || width * height > maxPixels)
        {
            throw new InvalidDataException(label + " hors limites de dimensions/pixels.");
        }
    }

    private static bool HasRasterSignature(ReadOnlySpan<byte> b)
        => b.StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 })
            || b.StartsWith(new byte[] { 255, 216, 255 })
            || b.StartsWith("GIF87a"u8) || b.StartsWith("GIF89a"u8)
            || (b.Length >= 12 && b[..4].SequenceEqual("RIFF"u8) && b[8..12].SequenceEqual("WEBP"u8));

    private static async Task<byte[]> ReadLimitedAsync(Stream input, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[64 * 1024];
        while (true)
        {
            var n = await input.ReadAsync(chunk.AsMemory(), ct);
            if (n == 0) break;
            if (buffer.Length + n > MaxEncodedBytes)
            {
                throw new InvalidDataException("Entrée encodée trop volumineuse.");
            }
            await buffer.WriteAsync(chunk.AsMemory(0, n), ct);
        }
        return buffer.ToArray();
    }
}
