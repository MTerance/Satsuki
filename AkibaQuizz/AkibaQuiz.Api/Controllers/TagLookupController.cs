using AkibaQuiz.Api.Security;
using AkibaQuiz.Application.Interfaces.References;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OrchardCore.Admin;
using OrchardCore.Security.Permissions;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace AkibaQuiz.Api.Controllers;

[Authorize]
[ResponseCache(
    Duration = 0,
    Location = ResponseCacheLocation.None,
    NoStore = true)]
public sealed class TagLookupController(
    ITagLookupService tagLookupService,
    IAuthorizationService authorizationService)
    : Controller
{
    [HttpGet]
    [Admin("AkibaQuizz/Tags/Search")]
    public async Task<IActionResult> Search(
        CancellationToken ct,
        [FromQuery] string? term = null,
        [FromQuery] int limit = 20)
    {
        var authorized =
            await authorizationService.AuthorizeAsync(
                User,
                QuizPermissions.ViewQuizCatalog);

        if (!authorized)
        {
            authorized =
                await authorizationService.AuthorizeAsync(
                    User,
                    QuizPermissions.ManageQuizQuestions);
        }

        if (!authorized)
        {
            authorized =
                await authorizationService.AuthorizeAsync(
                    User,
                    QuizPermissions.ManageQuizGames);
        }

        if (!authorized)
        {
            return Forbid();
        }

        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }

        if ((term?.Trim().Length ?? 0) > 80)
        {
            return BadRequest(new
            {
                error =
                    "La recherche est limitée à 80 caractères."
            });
        }

        var result = await tagLookupService.SearchAsync(
            term,
            limit,
            ct);

        return Json(new
        {
            items = result.Items.Select(tag => new
            {
                id = tag.Id.ToString(
                    CultureInfo.InvariantCulture),

                name = tag.Name,

                color = tag.Color
            }),

            hasMore = result.HasMore
        });
    }
}