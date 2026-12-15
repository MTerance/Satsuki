using System.Text;
using System.Text.Json;

using AkibaQuiz.Web.Middleware;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Logging;

using Xunit;

namespace AkibaQuiz.Web.Tests.Middleware;

/// <summary>
/// Validation unitaire de la protection HTTP.
/// Version : 1.0.0
/// TP I.3.6.7.7.1.6
/// </summary>
public sealed class ApiExceptionMiddlewareTests
{
    // ==========================================
    // 01 - FIXTURES SYNTHETIQUES
    // ==========================================

    private const string AdminSecret =
        "SYNTHETIC_ADMIN_SECRET_MU";

    private const string CielSecret =
        "SYNTHETIC_CIEL_SECRET_MU";

    private const string InternalMessage =
        "SYNTHETIC_INTERNAL_EXCEPTION_MESSAGE";

    private const string InternalPath =
        "/app/private/internal-source.cs";

    private const string TraceId =
        "AQS-MIDDLEWARE-TEST-TRACE";


    // ==========================================
    // 02 - CONTEXTE HTTP
    // ==========================================

    private static DefaultHttpContext CreateContext(
        string path = "/api/admin/questions-answers")
    {
        var context = new DefaultHttpContext();

        context.Request.Path = path;

        context.Request.Method = HttpMethods.Get;

        context.TraceIdentifier = TraceId;

        context.Request.Headers["X-Akiba-Admin-Key"] =
            AdminSecret;

        context.Request.Headers["X-Akiba-Ciel-Key"] =
            CielSecret;

        context.Response.Body = new MemoryStream();

        return context;
    }


    // ==========================================
    // 03 - EXCEPTION SIMULEE
    // ==========================================

    private static Task ThrowUnexpectedException(
        HttpContext context)
    {
        throw new InvalidOperationException(
            $"{InternalMessage}; " +
            $"{InternalPath}; " +
            $"{AdminSecret}; " +
            $"{CielSecret}");
    }

    private static async Task<TestResult> ExecuteFailureAsync(
        string path = "/api/admin/questions-answers")
    {
        var context = CreateContext(path);

        var logger = new RecordingLogger();

        var middleware = new ApiExceptionMiddleware(
            ThrowUnexpectedException,
            logger);

        await middleware.InvokeAsync(context);

        var body = ReadBody(context);

        return new TestResult(
            context,
            body,
            logger);
    }

    private static string ReadBody(
        HttpContext context)
    {
        var stream = Assert.IsType<MemoryStream>(
            context.Response.Body);

        return Encoding.UTF8.GetString(
            stream.ToArray());
    }


    // ==========================================
    // 04 - TRAITEMENT NORMAL
    // ==========================================

    [Fact]
    public async Task MU01_ValidApiResponseIsPreserved()
    {
        var context = CreateContext();

        var logger = new RecordingLogger();

        var middleware = new ApiExceptionMiddleware(
            async http =>
            {
                http.Response.StatusCode =
                    StatusCodes.Status201Created;

                http.Response.Headers["X-Test"] =
                    "preserved";

                await http.Response.WriteAsync(
                    "Valid response");
            },
            logger);

        await middleware.InvokeAsync(context);

        Assert.Equal(
            StatusCodes.Status201Created,
            context.Response.StatusCode);

        Assert.Equal(
            "preserved",
            context.Response.Headers["X-Test"].ToString());

        Assert.Equal(
            "Valid response",
            ReadBody(context));

        Assert.Empty(logger.Entries);
    }


    // ==========================================
    // 05 - PROTECTION DES ROUTES API
    // ==========================================

    [Fact]
    public async Task MU02_AdminExceptionReturns500()
    {
        var result = await ExecuteFailureAsync(
            "/api/admin/questions-answers");

        Assert.Equal(
            StatusCodes.Status500InternalServerError,
            result.Context.Response.StatusCode);
    }

    [Fact]
    public async Task MU03_CatalogExceptionReturns500()
    {
        var result = await ExecuteFailureAsync(
            "/api/catalog/games");

        Assert.Equal(
            StatusCodes.Status500InternalServerError,
            result.Context.Response.StatusCode);
    }


    // ==========================================
    // 06 - FORMAT DE REPONSE
    // ==========================================

    [Fact]
    public async Task MU04_ResponseContentTypeIsProblemJson()
    {
        var result = await ExecuteFailureAsync();

        Assert.Equal(
            "application/problem+json",
            result.Context.Response.ContentType?
                .Split(';')[0]
                .Trim());
    }

    [Fact]
    public async Task MU05_ProblemDetailsIsValid()
    {
        var result = await ExecuteFailureAsync();

        using var document =
            JsonDocument.Parse(result.Body);

        var root = document.RootElement;

        Assert.Equal(
            500,
            root.GetProperty("status").GetInt32());

        Assert.Equal(
            "Erreur interne du serveur.",
            root.GetProperty("title").GetString());

        Assert.Equal(
            "Une erreur inattendue est survenue.",
            root.GetProperty("detail").GetString());
    }


    // ==========================================
    // 07 - CONFIDENTIALITE DES REPONSES
    // ==========================================

    [Fact]
    public async Task MU06_AdminSecretIsNotReturned()
    {
        var result = await ExecuteFailureAsync();

        Assert.DoesNotContain(
            AdminSecret,
            result.Body);

        Assert.False(
            result.Context.Response.Headers.ContainsKey(
                "X-Akiba-Admin-Key"));

        Assert.All(
            result.Context.Response.Headers.Values,
            value => Assert.DoesNotContain(
                AdminSecret,
                value.ToString()));
    }

    [Fact]
    public async Task MU07_CielSecretIsNotReturned()
    {
        var result = await ExecuteFailureAsync();

        Assert.DoesNotContain(
            CielSecret,
            result.Body);

        Assert.False(
            result.Context.Response.Headers.ContainsKey(
                "X-Akiba-Ciel-Key"));

        Assert.All(
            result.Context.Response.Headers.Values,
            value => Assert.DoesNotContain(
                CielSecret,
                value.ToString()));
    }

    [Fact]
    public async Task MU08_InternalMessageIsNotReturned()
    {
        var result = await ExecuteFailureAsync();

        Assert.DoesNotContain(
            InternalMessage,
            result.Body);
    }

    [Fact]
    public async Task MU09_StackTraceIsNotReturned()
    {
        var result = await ExecuteFailureAsync();

        Assert.DoesNotContain(
            nameof(ThrowUnexpectedException),
            result.Body);

        Assert.DoesNotContain(
            "InvalidOperationException",
            result.Body);

        Assert.DoesNotContain(
            "stackTrace",
            result.Body,
            StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task MU10_InternalPathIsNotReturned()
    {
        var result = await ExecuteFailureAsync();

        Assert.DoesNotContain(
            InternalPath,
            result.Body);
    }


    // ==========================================
    // 08 - CORRELATION ET EN-TETES
    // ==========================================

    [Fact]
    public async Task MU11_TraceIdentifierIsPreserved()
    {
        var result = await ExecuteFailureAsync();

        using var document =
            JsonDocument.Parse(result.Body);

        Assert.Equal(
            TraceId,
            document.RootElement
                .GetProperty("traceId")
                .GetString());
    }

    [Fact]
    public async Task MU12_ResponseCannotBeCached()
    {
        var result = await ExecuteFailureAsync();

        Assert.Equal(
            "no-store",
            result.Context.Response
                .Headers["Cache-Control"]
                .ToString());
    }

    [Fact]
    public async Task MU13_ContentTypeSniffingIsDisabled()
    {
        var result = await ExecuteFailureAsync();

        Assert.Equal(
            "nosniff",
            result.Context.Response
                .Headers["X-Content-Type-Options"]
                .ToString());
    }

    [Fact]
    public async Task MU14_ExceptionIsLoggedWithTraceId()
    {
        var result = await ExecuteFailureAsync();

        var entry = Assert.Single(
            result.Logger.Entries);

        Assert.Equal(
            LogLevel.Error,
            entry.Level);

        Assert.Contains(
            TraceId,
            entry.Message);

        Assert.Contains(
            "InvalidOperationException",
            entry.Message);

        Assert.Contains(
            nameof(ThrowUnexpectedException),
            entry.Message);
    }


    // ==========================================
    // 09 - INTERRUPTION HTTP
    // ==========================================

    [Fact]
    public async Task MU15_ClientCancellationAbortsRequest()
    {
        var context = CreateContext();

        var logger = new RecordingLogger();

        var lifetime = new RecordingLifetimeFeature();

        using var cancellation =
            new CancellationTokenSource();

        cancellation.Cancel();

        lifetime.RequestAborted =
            cancellation.Token;

        context.Features.Set<IHttpRequestLifetimeFeature>(
            lifetime);

        var middleware = new ApiExceptionMiddleware(
            _ => Task.FromCanceled(cancellation.Token),
            logger);

        await middleware.InvokeAsync(context);

        Assert.True(lifetime.Aborted);

        Assert.Empty(ReadBody(context));

        Assert.NotEqual(
            StatusCodes.Status500InternalServerError,
            context.Response.StatusCode);

        Assert.Empty(logger.Entries);
    }

    [Fact]
    public async Task MU16_StartedResponseAbortsConnection()
    {
        var context = CreateContext();

        var logger = new RecordingLogger();

        var lifetime = new RecordingLifetimeFeature();

        var responseBody = new MemoryStream();

        var responseFeature =
            new StartedResponseFeature
            {
                StatusCode = StatusCodes.Status200OK
            };

        context.Features.Set<IHttpRequestLifetimeFeature>(
            lifetime);

        context.Features.Set<IHttpResponseFeature>(
            responseFeature);

        context.Features.Set<IHttpResponseBodyFeature>(
            new StreamResponseBodyFeature(responseBody));

        var middleware = new ApiExceptionMiddleware(
            ThrowUnexpectedException,
            logger);

        await middleware.InvokeAsync(context);

        Assert.True(lifetime.Aborted);

        Assert.Equal(
            StatusCodes.Status200OK,
            responseFeature.StatusCode);

        Assert.Equal(
            0L,
            responseBody.Length);

        Assert.Single(logger.Entries);
    }


    // ==========================================
    // 10 - PERIMETRE DU MIDDLEWARE
    // ==========================================

    [Fact]
    public async Task MU17_NonApiExceptionIsPropagated()
    {
        var context = CreateContext("/Admin");

        var logger = new RecordingLogger();

        var middleware = new ApiExceptionMiddleware(
            ThrowUnexpectedException,
            logger);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => middleware.InvokeAsync(context));

        Assert.Empty(logger.Entries);
    }

    [Fact]
    public async Task MU18_ApiaryIsNotAnApiPath()
    {
        var context = CreateContext("/apiary");

        var logger = new RecordingLogger();

        var middleware = new ApiExceptionMiddleware(
            ThrowUnexpectedException,
            logger);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => middleware.InvokeAsync(context));

        Assert.Empty(logger.Entries);
    }

    [Fact]
    public async Task MU19_ApiPathIsCaseInsensitive()
    {
        var result = await ExecuteFailureAsync(
            "/API/admin/questions-answers");

        Assert.Equal(
            StatusCodes.Status500InternalServerError,
            result.Context.Response.StatusCode);
    }


    // ==========================================
    // 11 - CONFIDENTIALITE DES JOURNAUX
    // ==========================================

    [Fact]
    public async Task MU20_SecretsAreNotLogged()
    {
        var result = await ExecuteFailureAsync();

        var entry = Assert.Single(
            result.Logger.Entries);

        Assert.DoesNotContain(
            AdminSecret,
            entry.Message);

        Assert.DoesNotContain(
            CielSecret,
            entry.Message);

        Assert.DoesNotContain(
            InternalMessage,
            entry.Message);

        Assert.Null(entry.Exception);

        Assert.All(
            entry.Values,
            value =>
            {
                Assert.DoesNotContain(
                    AdminSecret,
                    value);

                Assert.DoesNotContain(
                    CielSecret,
                    value);

                Assert.DoesNotContain(
                    InternalMessage,
                    value);
            });
    }


    // ==========================================
    // 12 - OBJETS DE SUPPORT
    // ==========================================

    private sealed record TestResult(
        DefaultHttpContext Context,
        string Body,
        RecordingLogger Logger);

    private sealed record LogEntry(
        LogLevel Level,
        string Message,
        Exception? Exception,
        IReadOnlyList<string> Values);

    private sealed class RecordingLogger
        : ILogger<ApiExceptionMiddleware>
    {
        public List<LogEntry> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(
            TState state)
            where TState : notnull
        {
            return null;
        }

        public bool IsEnabled(LogLevel logLevel)
        {
            return true;
        }

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            var values = new List<string>();

            if (state is
                IEnumerable<KeyValuePair<string, object?>> pairs)
            {
                foreach (var pair in pairs)
                {
                    values.Add(
                        pair.Value?.ToString() ?? "");
                }
            }

            Entries.Add(
                new LogEntry(
                    logLevel,
                    formatter(state, exception),
                    exception,
                    values));
        }
    }

    private sealed class RecordingLifetimeFeature
        : IHttpRequestLifetimeFeature
    {
        public CancellationToken RequestAborted
        {
            get;
            set;
        }

        public bool Aborted
        {
            get;
            private set;
        }

        public void Abort()
        {
            Aborted = true;
        }
    }

    private sealed class StartedResponseFeature
        : HttpResponseFeature
    {
        public override bool HasStarted => true;
    }
}