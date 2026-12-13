using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

namespace AkibaQuiz.Web.Middleware;

/// <summary>
/// Protection des réponses HTTP des API AkibaQuizz.
///
/// Version : 1.0.0
/// TP I.3.6.7.7.1
/// </summary>
public sealed class ApiExceptionMiddleware
{
    private readonly RequestDelegate _next;

    private readonly ILogger<ApiExceptionMiddleware> _logger;

    public ApiExceptionMiddleware(
        RequestDelegate next,
        ILogger<ApiExceptionMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        if (!IsApiRequest(context))
        {
            await _next(context);
            return;
        }

        try
        {
            await _next(context);
        }
        catch (OperationCanceledException)
            when (context.RequestAborted.IsCancellationRequested)
        {
            // Le client a interrompu sa requête.
            // Ne pas tenter d'écrire une réponse HTTP 500.

            context.Abort();
        }
        catch (Exception exception)
        {
            await HandleExceptionAsync(
                context,
                exception);
        }
    }

    private static bool IsApiRequest(
        HttpContext context)
    {
        return context.Request.Path.StartsWithSegments(
            "/api",
            StringComparison.OrdinalIgnoreCase);
    }

    private async Task HandleExceptionAsync(
        HttpContext context,
        Exception exception)
    {
        string traceId = context.TraceIdentifier;

        // Ne pas enregistrer les en-têtes HTTP,
        // les clés API ou le corps de la requête.

        _logger.LogError(
            "Unhandled API exception. " +
            "TraceId: {TraceId}. " +
            "ExceptionType: {ExceptionType}. " +
            "StackTrace: {StackTrace}",
            traceId,
            exception.GetType().FullName,
            exception.StackTrace);

        if (context.Response.HasStarted)
        {
            // Les en-têtes HTTP ont déjà été transmis.
            // Il est impossible de remplacer la réponse.

            context.Abort();
            return;
        }

        context.Response.Clear();

        context.Response.StatusCode =
            StatusCodes.Status500InternalServerError;

        context.Response.Headers["Cache-Control"] =
            "no-store";

        context.Response.Headers["Pragma"] =
            "no-cache";

        context.Response.Headers["X-Content-Type-Options"] =
            "nosniff";

        var problem = new ProblemDetails
        {
            Status =
                StatusCodes.Status500InternalServerError,

            Title =
                "Erreur interne du serveur.",

            Detail =
                "Une erreur inattendue est survenue."
        };

        problem.Extensions["traceId"] = traceId;

        await context.Response.WriteAsJsonAsync(
            problem,
            options: null,
            contentType: "application/problem+json",
            cancellationToken: context.RequestAborted);
    }
}