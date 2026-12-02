using System.Threading;
using System.Threading.Tasks;
using AkibaQuiz.Api.Admin.GameCatalog;
using AkibaQuiz.Api.Security;
using AkibaQuiz.Application.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OrchardCore.Admin;

namespace AkibaQuiz.Api.Controllers;

[Authorize]
[ResponseCache(
    Duration = 0,
    Location = ResponseCacheLocation.None,
    NoStore = true)]
public sealed class GameCatalogController(
    IGameService gameService,
    IAuthorizationService authorizationService)
    : Controller
{
    [HttpGet]
    [Admin(
        "AkibaQuizz/Games",
        "AkibaQuizzGameCatalogIndex")]
    public async Task<IActionResult> Index(
        CancellationToken ct)
    {
        // ==========================================
        // 1. AUTORISATION
        // ==========================================

        if (!await authorizationService.AuthorizeAsync(
                User,
                QuizPermissions.ViewQuizCatalog))
        {
            return Forbid();
        }

        // ==========================================
        // 2. PERMISSIONS COMPLEMENTAIRES
        // ==========================================

        bool canManageGames =
            await authorizationService.AuthorizeAsync(
                User,
                QuizPermissions.ManageQuizGames);

        // ==========================================
        // 3. CHARGEMENT DES RESUMES
        // ==========================================

        var games = await gameService
            .GetSummariesAsync(ct);

        // ==========================================
        // 4. VIEWMODEL
        // ==========================================

        var model = new GameCatalogIndexVm
        {
            Games = games,

            CanManageGames = canManageGames
        };

        return View(model);
    }
}