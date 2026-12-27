using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NetVips;
using OrchardCore.Media;
using OrchardCore.Media.LocalResize;
using OrchardCore.Media.Processing;
using OrchardCore.Media.Services;

if (args.Length != 1) { return 2; }
var results = new List<Result>();
var root = Path.Combine(Path.GetTempPath(), "AqsMediaSec2b-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
try
{
    var t1 = Path.Combine(root, "Tenant1");
    var t2 = Path.Combine(root, "Tenant2");
    var web = Path.Combine(root, "wwwroot");
    Directory.CreateDirectory(web);
    Directory.CreateDirectory(Path.Combine(t1, "Media"));
    Directory.CreateDirectory(Path.Combine(t2, "Media"));
    var media1 = Path.Combine(t1, "Media", "image.png");
    var media2 = Path.Combine(t2, "Media", "image.png");
    var original = Png(200, 100);
    File.WriteAllBytes(media1, original);
    File.WriteAllBytes(media2, original);
    var opts = Options.Create(new MediaOptions
    {
        AssetsRequestPath = "/media", AssetsPath = "Media", SupportedSizes = [50, 100, 200],
        UseTokenizedQueryString = true, MaxCacheDays = 1,
    });
    var tokens = new MediaTokenService(Options.Create(new MediaTokenOptions { HashKey = Enumerable.Range(1, 32).Select(x => (byte)x).ToArray() }));
    var parser = new LocalMediaCommandParser(tokens, opts);
    using var cache1 = PrivateResizeCache.Create(t1, "Media", web);
    using var cache2 = PrivateResizeCache.Create(t2, "Media", web);
    using var provider1 = new MediaFileProvider("/media", Path.Combine(t1, "Media"));
    using var provider2 = new MediaFileProvider("/media", Path.Combine(t2, "Media"));
    using var limiter1 = new LocalResizeLimiter();
    using var limiter2 = new LocalResizeLimiter();
    var engine1 = new CountingEngine();
    var engine2 = new CountingEngine();
    var middleware1 = new LocalMediaResizeMiddleware(provider1, engine1, parser, cache1, opts, limiter1,
        NullLogger<LocalMediaResizeMiddleware>.Instance);
    var middleware2 = new LocalMediaResizeMiddleware(provider2, engine2, parser, cache2, opts, limiter2,
        NullLogger<LocalMediaResizeMiddleware>.Instance);

    await Test("HTTP-01 original sans commandes: middleware suivant", async () =>
    {
        var ctx = await Request(middleware1, "/media/image.png", "");
        Check(ctx.Response.StatusCode == 418);
    });
    await Test("HTTP-02 GET redimensionne et conserve original", async () =>
    {
        var ctx = await Request(middleware1, "/media/image.png", "?width=100");
        Check(ctx.Response.StatusCode == 200 && ctx.Response.ContentType == "image/png");
        Size(ctx, 100, 50);
        Check(original.SequenceEqual(File.ReadAllBytes(media1)));
        Check(ctx.Response.Headers.CacheControl.ToString() == "no-store");
    });
    await Test("CACHE-01 seconde requete: cache hit", async () =>
    {
        int count = engine1.Count;
        var ctx = await Request(middleware1, "/media/image.png", "?width=100");
        Size(ctx, 100, 50);
        Check(engine1.Count == count);
    });
    await Test("CACHE-02 aucun fichier genere sous Media ou wwwroot", () =>
    {
        Check(Directory.GetFiles(Path.Combine(t1, "Media")).Length == 1);
        Check(Directory.GetFiles(web, "*", SearchOption.AllDirectories).Length == 0);
        Check(Directory.GetFiles(Path.Combine(t1, "aqs-resize-cache-v2"), "*.bin").Length > 0);
        return Task.CompletedTask;
    });
    await Test("HTTP-03 HEAD sans corps", async () =>
    {
        var ctx = await Request(middleware1, "/media/image.png", "?width=100", "HEAD");
        Check(ctx.Response.StatusCode == 200 && ctx.Response.ContentLength > 0 && ctx.Response.Body.Length == 0);
    });
    await Test("HTTP-04 POST non traite", async () =>
    {
        Check((await Request(middleware1, "/media/image.png", "?width=100", "POST")).Response.StatusCode == 418);
    });
    await Test("HTTP-05 version seule non traitee", async () =>
    {
        Check((await Request(middleware1, "/media/image.png", "?v=1")).Response.StatusCode == 418);
    });
    await Test("TOKEN-01 taille non signee non autorisee", async () =>
    {
        Check((await Request(middleware1, "/media/image.png", "?width=77")).Response.StatusCode == 418);
    });
    var signed = Query(tokens.AddTokenToPath("/media/image.png?width=76&v=123#anchor"));
    await Test("TOKEN-02 v2 autorise une taille bornee hors liste", async () =>
    {
        Check(signed.Contains("token=v2.", StringComparison.Ordinal));
        var ctx = await Request(middleware1, "/media/image.png", signed);
        Size(ctx, 76, 38);
    });
    await Test("TOKEN-03 modification d'une commande signee", async () =>
    {
        var bad = signed.Replace("width=76", "width=88", StringComparison.Ordinal);
        Check((await Request(middleware1, "/media/image.png", bad)).Response.StatusCode == 418);
    });
    await Test("TOKEN-04 token v1 limite aux tailles publiques", async () =>
    {
        Size(await Request(middleware1, "/media/image.png", "?width=100&token=legacy"), 100, 50);
        Check((await Request(middleware1, "/media/image.png", "?width=77&token=legacy")).Response.StatusCode == 418);
    });
    await Test("TOKEN-05 parametre duplique refuse", async () =>
    {
        Check((await Request(middleware1, "/media/image.png", "?width=100&width=50")).Response.StatusCode == 418);
    });
    await Test("TOKEN-06 HMAC lie les noms pas uniquement les valeurs", async () =>
    {
        var wrong = signed.Replace("width=76", "height=76", StringComparison.Ordinal);
        Check((await Request(middleware1, "/media/image.png", wrong)).Response.StatusCode == 418);
    });
    await Test("SEC-01 chemin ambigu refuse", async () =>
    {
        Check((await Request(middleware1, "/media/../image.png", "?width=100")).Response.StatusCode is 400 or 418);
    });
    await Test("SEC-02 permission refusee avant hit cache", async () =>
    {
        var ctx = Context("/media/image.png", "?width=100");
        var auth = new TestAuthorization(false);
        var secure = new SecureMediaMiddleware(c => middleware1.InvokeAsync(c, Next), opts);
        int before = engine1.Count;
        await secure.Invoke(ctx, auth, new TestAuthentication());
        Check(ctx.Response.StatusCode == 404 && ctx.Response.Body.Length == 0 && engine1.Count == before && auth.Calls == 1);
    });
    await Test("SEC-03 permission accordee meme URL", async () =>
    {
        var ctx = Context("/media/image.png", "?width=100");
        var auth = new TestAuthorization(true);
        var secure = new SecureMediaMiddleware(c => middleware1.InvokeAsync(c, Next), opts);
        await secure.Invoke(ctx, auth, new TestAuthentication());
        Size(ctx, 100, 50);
        Check(auth.Calls == 1 && ctx.Response.Headers.CacheControl.ToString() == "no-store");
    });
    await Test("SEC-04 cache refuse au sein de la racine media/web", () =>
    {
        Reject(() => PrivateResizeCache.Create(t1, "aqs-resize-cache-v2", web));
        Reject(() => PrivateResizeCache.Create(t1, "Media", t1));
        return Task.CompletedTask;
    });
    await Test("CACHE-03 isolation de deux tenants meme chemin et contenu", async () =>
    {
        int count = engine2.Count;
        Size(await Request(middleware2, "/media/image.png", "?width=100"), 100, 50);
        Check(engine2.Count == count + 1);
    });
    await Test("CACHE-04 source remplacee invalide le cache", async () =>
    {
        int count = engine1.Count;
        File.WriteAllBytes(media1, Png(100, 200));
        Size(await Request(middleware1, "/media/image.png", "?width=100"), 100, 200);
        Check(engine1.Count == count + 1);
    });
    await Test("CACHE-05 source supprimee: aucun rendu cache", async () =>
    {
        File.Delete(media1);
        var ctx = await Request(middleware1, "/media/image.png", "?width=100");
        Check(ctx.Response.StatusCode == 418 && ctx.Response.Body.Length == 0);
        File.WriteAllBytes(media1, original);
    });
    await Test("LIM-01 admission bornee: 503 sans traitement", async () =>
    {
        await limiter1.Gate.WaitAsync();
        await limiter1.Gate.WaitAsync();
        try { Check((await Request(middleware1, "/media/image.png", "?width=100")).Response.StatusCode == 503); }
        finally { limiter1.Gate.Release(2); }
    });
    await Test("HTTP-06 sortie format WebP", async () =>
    {
        var ctx = await Request(middleware1, "/media/image.png", "?width=100&format=webp");
        Check(ctx.Response.ContentType == "image/webp");
        Size(ctx, 100, 50);
    });
    await Test("CACHE-06 nettoyage cible sans toucher aux originaux", async () =>
    {
        await cache1.CleanAsync(0, CancellationToken.None);
        Check(File.Exists(media1) && File.Exists(media2));
        Check(Directory.GetFiles(Path.Combine(t1, "aqs-resize-cache-v2"), "*.bin").Length == 0);
    });
}
catch (Exception ex)
{
    results.Add(new Result("Setup", false, ex.ToString()));
}
finally
{
    Directory.Delete(root, true);
}

var report = new { Lot = "MEDIA-SEC.2b", Version = "1.0.0-rc4", Count = results.Count,
    Passed = results.Count(x => x.Pass), Failed = results.Count(x => !x.Pass), Cases = results,
    Scope = "Actual patched Media assembly, synthetic requests/files; no full tenant host, database or production deployment." };
File.WriteAllText(args[0], JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
Console.WriteLine($"{report.Passed}/{report.Count} essais d'intégration");
return report.Count == 23 && report.Failed == 0 ? 0 : 1;

async Task Test(string name, Func<Task> run)
{
    try { await run(); results.Add(new Result(name, true, null)); Console.WriteLine("[PASS] " + name); }
    catch (Exception ex) { results.Add(new Result(name, false, ex.ToString())); Console.WriteLine("[FAIL] " + name + " : " + ex.Message); }
}

static void Check(bool condition)
{
    if (!condition) { throw new InvalidOperationException("Assertion non satisfaite."); }
}

static void Reject(Func<PrivateResizeCache> setup)
{
    try { using var unused = setup(); }
    catch (InvalidOperationException) { return; }
    throw new InvalidOperationException("Configuration dangereuse acceptee.");
}

static byte[] Png(int width, int height)
{
    using var img = Image.Black(width, height, bands: 3);
    return img.WriteToBuffer(".png");
}

static string Query(string url) => url[url.IndexOf('?')..].Split('#')[0];

static DefaultHttpContext Context(string path, string query, string method = "GET")
{
    var context = new DefaultHttpContext();
    context.Request.Path = path;
    context.Request.QueryString = new QueryString(query);
    context.Request.Method = method;
    context.Response.Body = new MemoryStream();
    return context;
}

static async Task<DefaultHttpContext> Request(LocalMediaResizeMiddleware app, string path, string query, string method = "GET")
{
    var context = Context(path, query, method);
    await app.InvokeAsync(context, Next);
    return context;
}

static Task Next(HttpContext context)
{
    context.Response.StatusCode = 418;
    return Task.CompletedTask;
}

static void Size(DefaultHttpContext ctx, int width, int height)
{
    Check(ctx.Response.StatusCode == 200);
    using var image = Image.NewFromBuffer(((MemoryStream)ctx.Response.Body).ToArray());
    Check(image.Width == width && image.Height == height);
}

internal sealed record Result(string Name, bool Pass, string Error);

internal sealed class CountingEngine : IImageProcessingEngine
{
    private readonly AkibaQuiz.MediaSec2.BoundedImageProcessingEngine _engine = new();
    public int Count { get; private set; }
    public Task<ImageProcessingResult> ProcessAsync(Stream input, ImageProcessingCommands c, CancellationToken cancellationToken = default)
    {
        Count++;
        return _engine.ProcessAsync(input, c, cancellationToken);
    }
}

internal sealed class TestAuthorization(bool allow) : IAuthorizationService
{
    public int Calls { get; private set; }
    public Task<AuthorizationResult> AuthorizeAsync(ClaimsPrincipal user, object resource, IEnumerable<IAuthorizationRequirement> requirements)
        => Result();
    public Task<AuthorizationResult> AuthorizeAsync(ClaimsPrincipal user, object resource, string policyName)
        => Result();
    private Task<AuthorizationResult> Result()
    {
        Calls++;
        return Task.FromResult(allow ? AuthorizationResult.Success() : AuthorizationResult.Failed());
    }
}

internal sealed class TestAuthentication : IAuthenticationService
{
    public Task<AuthenticateResult> AuthenticateAsync(HttpContext context, string scheme) => Task.FromResult(AuthenticateResult.NoResult());
    public Task ChallengeAsync(HttpContext context, string scheme, AuthenticationProperties properties) => Task.CompletedTask;
    public Task ForbidAsync(HttpContext context, string scheme, AuthenticationProperties properties) => Task.CompletedTask;
    public Task SignInAsync(HttpContext context, string scheme, ClaimsPrincipal principal, AuthenticationProperties properties) => Task.CompletedTask;
    public Task SignOutAsync(HttpContext context, string scheme, AuthenticationProperties properties) => Task.CompletedTask;
}
