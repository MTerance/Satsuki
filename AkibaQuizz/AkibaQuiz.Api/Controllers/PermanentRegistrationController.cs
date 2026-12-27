using AkibaQuiz.Api.Accounts;
using AkibaQuiz.Api.Accounts.Registration;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OrchardCore.Modules;

namespace AkibaQuiz.Api.Controllers;

[Feature(RegistrationFeature.Id)]
[AllowAnonymous]
[Route("compte")]
[ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
[RequestSizeLimit(16384)]
[RequestFormLimits(ValueCountLimit = 12, ValueLengthLimit = 8192)]
public sealed class PermanentRegistrationController(RegistrationSettings settings, RegistrationReadiness readiness,
    IPermanentRegistrationService service, RegistrationThrottle throttle) : Controller
{
    private async Task<bool> OpenAsync(CancellationToken ct)
    {
        Response.Headers["Referrer-Policy"] = "no-referrer";
        Response.Headers["X-Robots-Tag"] = "noindex, nofollow";
        Response.Headers["Cache-Control"] = "no-store, max-age=0";
        // HTTPS or an explicitly configured local loopback recipe origin.
        if (!settings.Enabled || settings.BaseUri is null) return false;
        if (!Request.IsHttps && !(settings.BaseUri.IsLoopback && settings.BaseUri.Scheme == "http")) return false;
        if (!string.Equals(Request.Host.Host, settings.BaseUri.Host, StringComparison.OrdinalIgnoreCase) ||
            (Request.Host.Port ?? (Request.IsHttps ? 443 : 80)) != settings.BaseUri.Port ||
            !string.Equals((Request.PathBase.Value ?? "").TrimEnd('/'), settings.BaseUri.AbsolutePath.TrimEnd('/'), StringComparison.Ordinal)) return false;
        return await readiness.IsReadyAsync(ct);
    }

    private bool Limited() => !throttle.TryConsume(HttpContext.Connection.RemoteIpAddress, DateTimeOffset.UtcNow);

    private ViewResult Page(RegistrationPageKind kind, string pseudo = "", string email = "",
        IReadOnlyList<RegistrationIssue>? issues = null, bool invalid = false) => View("Index", new RegistrationPage
    {
        Kind = kind, Pseudo = pseudo.Length <= 24 ? pseudo : "", Email = email.Length <= 254 ? email : "",
        TermsVersion = settings.TermsVersion, TermsUrl = settings.TermsUri?.AbsoluteUri ?? "",
        Issues = issues ?? Array.Empty<RegistrationIssue>(), InvalidForm = invalid
    });

    [HttpGet("inscription")]
    public async Task<IActionResult> Register(CancellationToken ct)
    {
        if (!await OpenAsync(ct)) return NotFound();
        if (User.Identity?.IsAuthenticated == true) return Redirect(Url.Content("~/"));
        return Page(RegistrationPageKind.Form);
    }

    [HttpPost("inscription")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RegisterPost([FromForm] RegistrationInput input, CancellationToken ct)
    {
        if (!settings.Enabled) return NotFound();
        if (Limited()) return StatusCode(429);
        if (!await OpenAsync(ct)) return NotFound();
        if (User.Identity?.IsAuthenticated == true) return Forbid();
        if (!ModelState.IsValid)
        {
            ModelState.Clear(); return Page(RegistrationPageKind.Form, invalid: true);
        }
        var result = await service.RegisterAsync(input, ct);
        // Do not pass password/model state back to the view.
        ModelState.Clear();
        return result.Outcome switch
        {
            RegistrationOutcome.Closed => NotFound(),
            RegistrationOutcome.InvalidInput => Page(RegistrationPageKind.Form, RegistrationPolicy.TrimPseudo(input.Pseudo), RegistrationPolicy.TrimEmail(input.Email), issues: result.Issues),
            _ => RedirectToAction(nameof(Notice))
        };
    }

    [HttpGet("inscription/envoyee")]
    public async Task<IActionResult> Notice(CancellationToken ct)
    {
        if (!await OpenAsync(ct)) return NotFound();
        return Page(RegistrationPageKind.Notice);
    }

    [HttpPost("inscription/renvoi")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Resend([FromForm] string? email, CancellationToken ct)
    {
        if (!settings.Enabled) return NotFound();
        if (Limited()) return StatusCode(429);
        if (!await OpenAsync(ct)) return NotFound();
        if (User.Identity?.IsAuthenticated == true) return Forbid();
        if (ModelState.IsValid)
        {
            var result = await service.ResendAsync(email, ct);
            if (result.Outcome == RegistrationOutcome.Closed) return NotFound();
        }
        ModelState.Clear();
        return RedirectToAction(nameof(Notice));
    }

    // Following an email link only displays a confirmation form; does not activate.
    [HttpGet("activation")]
    public async Task<IActionResult> Confirm(CancellationToken ct)
    {
        if (!await OpenAsync(ct)) return NotFound();
        if (User.Identity?.IsAuthenticated == true) return Forbid();
        return Page(RegistrationPageKind.Confirm);
    }

    [HttpPost("activation")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ConfirmPost([FromForm] string? code, CancellationToken ct)
    {
        if (!settings.Enabled) return NotFound();
        if (Limited()) return StatusCode(429);
        if (!await OpenAsync(ct)) return NotFound();
        if (User.Identity?.IsAuthenticated == true) return Forbid();
        if (!ModelState.IsValid) return Page(RegistrationPageKind.InvalidActivation);
        var result = await service.ConfirmAsync(code, ct);
        ModelState.Clear();
        return result.Outcome switch
        {
            RegistrationOutcome.Closed => NotFound(),
            RegistrationOutcome.Activated => Page(RegistrationPageKind.Activated),
            _ => Page(RegistrationPageKind.InvalidActivation)
        };
    }

}
