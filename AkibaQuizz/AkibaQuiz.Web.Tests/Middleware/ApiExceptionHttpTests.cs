using System.Net;
using System.Text.Json;

using AkibaQuiz.Web.Middleware;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

using Xunit;

namespace AkibaQuiz.Web.Tests.Middleware;

/// <summary>
/// Tests d'intégration HTTP avec Kestrel.
/// Version : 1.0.0
/// TP I.3.6.7.7.1.8
/// </summary>
public sealed class ApiExceptionHttpTests
    : IAsyncLifetime
{
    // ==========================================
    // 01 - FIXTURES
    // ==========================================

    private const string AdminSecret =
        "SYNTHETIC_HTTP_ADMIN_SECRET";

    private const string CielSecret =
        "SYNTHETIC_HTTP_CIEL_SECRET";

    private const string InternalMessage =
        "SYNTHETIC_HTTP_INTERNAL_ERROR";

    private const string InternalPath =
        "/app/private/source.cs";

    private const string TraceId =
        "AQS-HTTP-INTEGRATION-TRACE";

    private WebApplication _app = null!;

    private HttpClient _client = null!;


    // ==========================================
    // 02 - INITIALISATION DE L'HOTE
    // ==========================================

    public async Task InitializeAsync()
    {
        var builder = WebApplication.CreateBuilder(
            new WebApplicationOptions
            {
                EnvironmentName =
                    Environments.Development
            });

        builder.WebHost.ConfigureKestrel(
            options =>
            {
                options.Listen(
                    IPAddress.Loopback,
                    0);
            });

        _app = builder.Build();

        // Simule la présence d'une page
        // d'exception détaillée en Development.

        _app.UseDeveloperExceptionPage();

        // Identifiant stable pour les assertions.

        _app.Use(async (context, next) =>
        {
            context.TraceIdentifier = TraceId;

            await next(context);
        });

        // Véritable middleware AkibaQuizz.

        _app.UseMiddleware<ApiExceptionMiddleware>();


        // ======================================
        // 03 - ENDPOINTS SYNTHETIQUES
        // ======================================

        _app.MapGet(
            "/api/admin/success",
            () => Results.Json(new
            {
                success = true
            }));

        _app.MapGet(
            "/api/admin/failure",
            ThrowUnexpectedException);

        _app.MapGet(
            "/api/catalog/failure",
            ThrowUnexpectedException);

        _app.MapGet(
            "/api/status/{code:int}",
            (int code) => Results.StatusCode(code));

        _app.MapGet(
            "/non-api/failure",
            ThrowUnexpectedException);

        await _app.StartAsync();

        var server = _app.Services
            .GetRequiredService<IServer>();

        var addresses = server.Features
            .Get<IServerAddressesFeature>()
            ?? throw new InvalidOperationException(
                "Adresses Kestrel indisponibles.");

        var address = Assert.Single(
            addresses.Addresses);

        _client = new HttpClient
        {
            BaseAddress = new Uri(address),
            Timeout = TimeSpan.FromSeconds(15)
        };

        // Uniquement des secrets fictifs.

        _client.DefaultRequestHeaders.Add(
            "X-Akiba-Admin-Key",
            AdminSecret);

        _client.DefaultRequestHeaders.Add(
            "X-Akiba-Ciel-Key",
            CielSecret);
    }

    private static Task ThrowUnexpectedException(
        HttpContext context)
    {
        throw new InvalidOperationException(
            $"{InternalMessage}; " +
            $"{InternalPath}; " +
            $"{AdminSecret}; " +
            $"{CielSecret}");
    }


    // ==========================================
    // 04 - ARRET DE L'HOTE
    // ==========================================

    public async Task DisposeAsync()
    {
        _client?.Dispose();

        if (_app is not null)
        {
            try
            {
                await _app.StopAsync();
            }
            finally
            {
                await _app.DisposeAsync();
            }
        }
    }


    // ==========================================
    // 05 - TRAITEMENT NORMAL
    // ==========================================

    [Fact]
    public async Task HI01_ValidResponseIsPreserved()
    {
        using var response = await _client.GetAsync(
            "/api/admin/success");

        Assert.Equal(
            HttpStatusCode.OK,
            response.StatusCode);

        using var document = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync());

        Assert.True(
            document.RootElement
                .GetProperty("success")
                .GetBoolean());
    }


    // ==========================================
    // 06 - EXCEPTIONS INATTENDUES
    // ==========================================

    [Fact]
    public async Task HI02_AdminExceptionReturns500()
    {
        using var response = await _client.GetAsync(
            "/api/admin/failure");

        Assert.Equal(
            HttpStatusCode.InternalServerError,
            response.StatusCode);
    }

    [Fact]
    public async Task HI03_CatalogExceptionReturns500()
    {
        using var response = await _client.GetAsync(
            "/api/catalog/failure");

        Assert.Equal(
            HttpStatusCode.InternalServerError,
            response.StatusCode);
    }


    // ==========================================
    // 07 - FORMAT ET CONFIDENTIALITE
    // ==========================================

    [Fact]
    public async Task HI04_ResponseIsProblemJson()
    {
        using var response = await _client.GetAsync(
            "/api/admin/failure");

        Assert.Equal(
            "application/problem+json",
            response.Content.Headers.ContentType?.MediaType);

        using var document = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync());

        Assert.Equal(
            500,
            document.RootElement
                .GetProperty("status")
                .GetInt32());
    }

    [Fact]
    public async Task HI05_SensitiveDataIsNotReturned()
    {
        using var response = await _client.GetAsync(
            "/api/admin/failure");

        var body =
            await response.Content.ReadAsStringAsync();

        Assert.DoesNotContain(AdminSecret, body);

        Assert.DoesNotContain(CielSecret, body);

        Assert.DoesNotContain(InternalMessage, body);

        Assert.DoesNotContain(InternalPath, body);

        Assert.DoesNotContain(
            nameof(ThrowUnexpectedException),
            body);

        Assert.DoesNotContain(
            "InvalidOperationException",
            body);

        foreach (var header in
            response.Headers.Concat(response.Content.Headers))
        {
            foreach (var value in header.Value)
            {
                Assert.DoesNotContain(
                    AdminSecret, value);

                Assert.DoesNotContain(
                    CielSecret, value);
            }
        }

        Assert.False(
            response.Headers.Contains(
                "X-Akiba-Admin-Key"));

        Assert.False(
            response.Headers.Contains(
                "X-Akiba-Ciel-Key"));
    }


    // ==========================================
    // 08 - CORRELATION
    // ==========================================

    [Fact]
    public async Task HI06_TraceIdIsPreserved()
    {
        using var response = await _client.GetAsync(
            "/api/admin/failure");

        using var document = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync());

        Assert.Equal(
            TraceId,
            document.RootElement
                .GetProperty("traceId")
                .GetString());
    }


    // ==========================================
    // 09 - EN-TETES DE PROTECTION
    // ==========================================

    [Fact]
    public async Task HI07_SecurityHeadersArePresent()
    {
        using var response = await _client.GetAsync(
            "/api/admin/failure");

        Assert.True(
            response.Headers.CacheControl?.NoStore == true);

        Assert.Contains(
            "nosniff",
            response.Headers.GetValues(
                "X-Content-Type-Options"));
    }


    // ==========================================
    // 10 - NON-REGRESSION DES STATUTS
    // ==========================================

    [Fact]
    public async Task HI08_KnownStatusesArePreserved()
    {
        foreach (var code in new[]
        {
            400, 401, 404, 409
        })
        {
            using var response = await _client.GetAsync(
                $"/api/status/{code}");

            Assert.Equal(
                code,
                (int)response.StatusCode);
        }
    }


    // ==========================================
    // 11 - PRIORITE SUR DEVELOPER EXCEPTION PAGE
    // ==========================================

    [Fact]
    public async Task HI09_DeveloperPageDoesNotLeakApiErrors()
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            "/api/admin/failure");

        request.Headers.Accept.ParseAdd("text/html");

        using var response =
            await _client.SendAsync(request);

        Assert.Equal(
            HttpStatusCode.InternalServerError,
            response.StatusCode);

        Assert.Equal(
            "application/problem+json",
            response.Content.Headers.ContentType?.MediaType);

        var body =
            await response.Content.ReadAsStringAsync();

        Assert.DoesNotContain(
            "<html",
            body,
            StringComparison.OrdinalIgnoreCase);

        Assert.DoesNotContain(AdminSecret, body);

        Assert.DoesNotContain(CielSecret, body);

        Assert.DoesNotContain(InternalMessage, body);
    }


    // ==========================================
    // 12 - COMPORTEMENT HORS API
    // ==========================================

    [Fact]
    public async Task HI10_NonApiErrorsRemainOutsideMiddleware()
    {
        // Les secrets et messages de ce test
        // sont exclusivement synthétiques.

        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            "/non-api/failure");

        request.Headers.Accept.ParseAdd("text/plain");

        using var response =
            await _client.SendAsync(request);

        Assert.Equal(
            HttpStatusCode.InternalServerError,
            response.StatusCode);

        var body =
            await response.Content.ReadAsStringAsync();

        // La DeveloperExceptionPage traite
        // cette exception hors du périmètre API.

        Assert.Contains(InternalMessage, body);
    }
}