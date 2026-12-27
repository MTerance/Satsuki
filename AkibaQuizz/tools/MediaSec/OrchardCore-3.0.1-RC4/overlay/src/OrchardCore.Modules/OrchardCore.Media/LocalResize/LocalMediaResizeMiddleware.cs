using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OrchardCore.Media.Processing;
using OrchardCore.Routing;

namespace OrchardCore.Media.LocalResize;

// Per tenant, admission limited before reading source/cache. No unbounded queue.
internal sealed class LocalResizeLimiter : IDisposable
{
    internal SemaphoreSlim Gate { get; } = new(2, 2);
    public void Dispose() => Gate.Dispose();
}

internal sealed class LocalMediaResizeMiddleware : IMiddleware
{
    private static readonly HashSet<string> _extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".png", ".webp", ".gif",
    };
    private readonly IMediaFileProvider _provider;
    private readonly IImageProcessingEngine _engine;
    private readonly LocalMediaCommandParser _parser;
    private readonly PrivateResizeCache _cache;
    private readonly MediaOptions _options;
    private readonly LocalResizeLimiter _limiter;
    private readonly ILogger<LocalMediaResizeMiddleware> _logger;

    public LocalMediaResizeMiddleware(IMediaFileProvider provider, IImageProcessingEngine engine,
        LocalMediaCommandParser parser, PrivateResizeCache cache, IOptions<MediaOptions> options,
        LocalResizeLimiter limiter, ILogger<LocalMediaResizeMiddleware> logger)
    {
        _provider = provider; _engine = engine; _parser = parser;
        _cache = cache; _options = options.Value; _limiter = limiter; _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context, RequestDelegate next)
    {
        var request = context.Request;
        if ((!HttpMethods.IsGet(request.Method) && !HttpMethods.IsHead(request.Method)) ||
            !request.Path.StartsWithNormalizedSegments(_options.AssetsRequestPath, StringComparison.OrdinalIgnoreCase, out var remaining) ||
            !_extensions.Contains(Path.GetExtension(remaining.Value ?? "")) || request.Query.Count == 0)
        {
            await next(context);
            return;
        }

        if (!TryPath(remaining.Value, out var relative))
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            context.Response.Headers.CacheControl = "no-store";
            return;
        }
        var commands = _parser.Parse(request.Query, Path.GetExtension(relative));
        if (commands is null)
        {
            await next(context);
            return;
        }

        // SecureMediaMiddleware is registered before this middleware in Startup.
        // Never allow a transformed cache response before the source exists and is re-read.
        var ct = context.RequestAborted;
        if (!await _limiter.Gate.WaitAsync(0, ct))
        {
            context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            context.Response.Headers.RetryAfter = "1";
            context.Response.Headers.CacheControl = "no-store";
            return;
        }
        byte[] output = null;
        try
        {
            var file = ResolvePhysical(relative);
            if (file != null && file.Exists && file.Length > 0 &&
                file.Length <= AkibaQuiz.MediaSec2.BoundedImageProcessingEngine.MaxEncodedBytes)
            {
                byte[] source;
                await using (var stream = file.CreateReadStream())
                {
                    source = await PrivateResizeCache.ReadBoundedAsync(stream, ct);
                }
                var key = PrivateResizeCache.Key(relative, source, commands);
                output = await _cache.TryReadAsync(key, _options.MaxCacheDays, ct);
                if (output == null)
                {
                    using var input = new MemoryStream(source, writable: false);
                    using var result = await _engine.ProcessAsync(input, commands, ct);
                    if (result.ContentType != MediaResizingConstants.FormatToContentType(commands.Format))
                    {
                        throw new InvalidDataException("Unexpected output MIME.");
                    }
                    output = await PrivateResizeCache.ReadBoundedAsync(result.Output, ct);
                    await _cache.TryWriteAsync(key, output, _options.MaxCacheDays, ct);
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException && ex is not OutOfMemoryException)
        {
            // Animated, corrupt, oversize or unsupported media: no cache entry.
            // Fail back to Orchard's existing authorized original-file middleware.
            _logger.LogWarning(ex, "Local image resizing failed; original fallback.");
            output = null;
        }
        finally
        {
            _limiter.Gate.Release();
        }
        if (output == null)
        {
            await next(context);
            return;
        }

        context.Response.StatusCode = StatusCodes.Status200OK;
        context.Response.ContentType = MediaResizingConstants.FormatToContentType(commands.Format);
        context.Response.ContentLength = output.LongLength;
        // Conservative until tenant recipe: no shared/browser cache for derivatives.
        // Server cache is private; authorization still runs for every request.
        context.Response.Headers.CacheControl = "no-store";
        context.Response.Headers["X-Content-Type-Options"] = "nosniff";
        context.Response.Headers.ContentSecurityPolicy = "default-src 'none'; style-src 'unsafe-inline'";
        if (!HttpMethods.IsHead(request.Method))
        {
            await context.Response.Body.WriteAsync(output.AsMemory(), ct);
        }
    }

    private static bool TryPath(string path, out string relative)
    {
        relative = null;
        if (string.IsNullOrEmpty(path) || path[0] != '/' || path.Length > 2048) { return false; }
        var parts = path[1..].Split('/');
        if (parts.Any(p => string.IsNullOrEmpty(p) || p is "." or ".." || p.EndsWith(' ') ||
            p.EndsWith('.') || p.Contains('\\') || p.Contains(':') || p.Contains('%') || p.Any(char.IsControl)))
        {
            return false;
        }
        relative = string.Join('/', parts);
        return true;
    }

    private IFileInfo ResolvePhysical(string relative)
    {
        // Only local Orchard provider supported by this lot; reject reparse points.
        if (_provider is not PhysicalFileProvider physical) { return null; }
        var info = _provider.GetFileInfo(relative);
        if (!info.Exists || info.IsDirectory || string.IsNullOrEmpty(info.PhysicalPath)) { return null; }
        var root = Path.GetFullPath(physical.Root);
        var full = Path.GetFullPath(info.PhysicalPath);
        if (!PrivateResizeCache.Within(root, full)) { return null; }
        var current = root;
        if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0) { return null; }
        foreach (var part in Path.GetRelativePath(root, full).Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
        {
            current = Path.Combine(current, part);
            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0) { return null; }
        }
        return info;
    }
}
