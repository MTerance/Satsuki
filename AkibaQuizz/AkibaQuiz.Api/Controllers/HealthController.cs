
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace AkibaQuiz.Api.Controllers;

[ApiController]
[AllowAnonymous]
[Route("api/health")]
[ResponseCache(
    NoStore = true,
    Location = ResponseCacheLocation.None)]
public sealed class HealthController(
    HealthCheckService healthCheckService)
    : ControllerBase
{
    /// <summary>
    /// Historical health endpoint.
    /// Preserved for backward compatibility.
    /// </summary>
    [HttpGet]
    public IActionResult Get()
    {
        return Ok(new
        {
            status = "Healthy",
            Application = "Akiba Quiz REST API",
            Timestamp = DateTimeOffset.UtcNow
        });
    }

    /// <summary>
    /// Checks whether the application is running.
    /// Does not access SQLite.
    /// </summary>
    [HttpGet("live")]
    public IActionResult Live()
    {
        return Ok(new
        {
            status = "Healthy"
        });
    }

    /// <summary>
    /// Checks whether the application dependencies
    /// are available.
    /// </summary>
    [HttpGet("ready")]
    public async Task<IActionResult> Ready(
        CancellationToken cancellationToken)
    {
        var report =
            await healthCheckService.CheckHealthAsync(
                registration =>
                    registration.Tags.Contains("ready"),
                cancellationToken
            );

        if (report.Entries.Count > 0 &&
            report.Status == HealthStatus.Healthy)
        {
            return Ok(new
            {
                status = "Healthy"
            });
        }

        return StatusCode(
            StatusCodes.Status503ServiceUnavailable,
            new
            {
                status = "Unhealthy"
            }
        );
    }
}
