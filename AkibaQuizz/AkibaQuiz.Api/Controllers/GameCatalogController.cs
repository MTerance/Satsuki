using AkibaQuiz.Api.Admin.GameCatalog;
using AkibaQuiz.Api.Security;
using AkibaQuiz.Application.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OrchardCore.Admin;

namespace AkibaQuiz.Api.Controllers;

[Authorize]
[ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class GameCatalogController(
    IMultimodeGameService gameService,
    IAuthorizationService authorizationService) : Controller
{
    [HttpGet]
    [Admin("AkibaQuizz/Games", "AkibaQuizzGameCatalogIndex")]
    public async Task<IActionResult> Index(
        [FromQuery] string? modeTag, [FromQuery] string? status, CancellationToken ct)
    {
        if (!await authorizationService.AuthorizeAsync(User, QuizPermissions.ViewQuizCatalog))
            return Forbid();

        status = string.IsNullOrEmpty(status) ? "active" : status;
        modeTag = string.IsNullOrEmpty(modeTag) ? null : modeTag;
        if (!ModelState.IsValid ||
            (modeTag is not null && !GameCatalogIndexVm.IsKnownMode(modeTag)) ||
            status is not ("active" or "archived" or "all"))
            return BadRequest("Filtre de catalogue invalide.");

        bool canManage = await authorizationService.AuthorizeAsync(User, QuizPermissions.ManageQuizGames);
        var all = await gameService.GetAllAsync(status != "active", ct);
        var games = all
            .Where(g => (modeTag is null || g.ModeTag == modeTag) &&
                        (status == "all" || g.IsArchived == (status == "archived")))
            .ToList();

        return View(new GameCatalogIndexVm
        {
            Games = games, ModeTag = modeTag, Status = status, CanManageGames = canManage
        });
    }
}
