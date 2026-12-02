
using System.Threading;
using System.Threading.Tasks;
using AkibaQuiz.Api.Admin.Dashboard;
using AkibaQuiz.Api.Security;
using AkibaQuiz.Application.Auditing;
using AkibaQuiz.Application.Interfaces;
using AkibaQuiz.Application.Interfaces.Dashboard;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OrchardCore.Admin;
using OrchardCore.Security.Permissions;

namespace AkibaQuiz.Api.Controllers;

[Authorize]
[ResponseCache(
    Duration = 0,
    Location = ResponseCacheLocation.None,
    NoStore = true)]
public sealed class QuizDashboardController(
    IQuizDashboardService dashboardService,
    IAuditEventReader auditEventReader,
    IAuthorizationService authorizationService)
    : Controller
{
    private const int RecentAuditPageSize = 10;

    [HttpGet]
    [Admin("AkibaQuizz/Dashboard")]
    public async Task<IActionResult> Index(
        CancellationToken cancellationToken)
    {

        if (!await authorizationService.AuthorizeAsync(
                User,
                QuizPermissions.ViewQuizCatalog))
        {
            return Forbid();
        }

        cancellationToken.ThrowIfCancellationRequested();

        bool canManageQuestions =
            await authorizationService.AuthorizeAsync(
                User,
                QuizPermissions.ManageQuizQuestions);

        bool canManageGames =
            await authorizationService.AuthorizeAsync(
                User,
                QuizPermissions.ManageQuizGames);

        bool canManageReferences =
            await authorizationService.AuthorizeAsync(
                User,
                QuizPermissions.ManageQuizReferences);

        bool canViewAudit =
            await authorizationService.AuthorizeAsync(
                User,
                QuizPermissions.ViewQuizAudit);

        bool canDeleteContent =
            await authorizationService.AuthorizeAsync(
                User,
                QuizPermissions.DeleteQuizContent);

        var snapshot =
            await dashboardService.GetSnapshotAsync(
                cancellationToken);

        cancellationToken.ThrowIfCancellationRequested();

        AuditPage? recentAudit = null;

        if (canViewAudit)
        {
            var auditFilter = new AuditFilter
            {
                Page = 1,
                PageSize = RecentAuditPageSize
            };

            recentAudit =
                await auditEventReader.SearchAsync(
                    auditFilter,
                    cancellationToken);
        }

        var model = new QuizDashboardViewModel
        {
            Snapshot = snapshot,

            RecentAudit = recentAudit,

            CanManageQuestions = canManageQuestions,

            CanManageGames = canManageGames,

            CanManageReferences = canManageReferences,

            CanViewAudit = canViewAudit,

            CanDeleteContent = canDeleteContent
        };

        return View(model);
    }
}
