
using AkibaQuiz.Api.Admin;
using AkibaQuiz.Api.Security;
using AkibaQuiz.Application.Interfaces;
using AkibaQuiz.Application.Services;
using AkibaQuiz.Contracts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OrchardCore.Admin;

namespace AkibaQuiz.Api.Controllers
{
    [Authorize]
    public sealed class QuizReferencesController : Controller
    {
        private readonly IReferenceService _referenceService;
        private readonly IAuthorizationService _authorizationService;

        public QuizReferencesController(
            IReferenceService referenceService,
            IAuthorizationService authorizationService)
        {
            _referenceService = referenceService;
            _authorizationService = authorizationService;
        }

        #region Catalogue
        [HttpGet]
        [Admin("AkibaQuiz/Studio/References")]
        public async Task<IActionResult> Index(
            CancellationToken ct,
            string? tab = null)
        {
            if (!await CanManageReferencesAsync())
            {
                return Forbid();
            }

            var activeTab = NormalizeTab(tab);

            var model = new ReferenceAdminVm
            {
                ActiveTab = activeTab
            };

            if (activeTab == "tags")
            {
                model.Tags =
                    await _referenceService
                        .GetTagsWithUsageAsync(ct);
            }
            else
            {
                model.Categories =
                    await _referenceService
                        .GetCategoriesWithUsageAsync(ct);
            }

            return View(model);
        }
        #endregion

        #region Categories

        [HttpPost]
        [ValidateAntiForgeryToken]
        [Admin("AkibaQuiz/Studio/CreateCategory")]
        public async Task<IActionResult> CreateCategory(
            string name,
            CancellationToken ct)
        {
            if (!await CanManageReferencesAsync())
            {
                return Forbid();
            }

            return await Execute(
                async () =>
                {
                    await _referenceService
                        .CreateCategoryAsync(name, ct);
                },
                "Catégorie créée.");
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [Admin("AkibaQuiz/Studio/RenameCategory")]
        public async Task<IActionResult> RenameCategory(
            long id,
            string name,
            CancellationToken ct,
            [FromForm] bool returnToIndex = false)
        {
            if (!await CanManageReferencesAsync())
            {
                return Forbid();
            }

            if (returnToIndex)
            {
                return await Execute(
                    () => _referenceService.RenameCategoryAsync(
                        id,
                        name,
                        ct),
                    "Catégorie renommée.");
            }
            try
            {
                await _referenceService.RenameCategoryAsync(
                    id,
                    name,
                    ct);

                return Ok();
            }
            catch (ApiValidationException ex)
            {
                return BadRequest(new
                {
                    error = ex.Message
                });
            }
            catch (ApiConflictException ex)
            {
                return Conflict(new
                {
                    error = ex.Message
                });
            }
            catch (KeyNotFoundException ex)
            {
                return NotFound(new
                {
                    error = ex.Message
                });
            }
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [Admin("AkibaQuiz/Studio/DeleteCategory")]
        public async Task<IActionResult> DeleteCategory(
            long id,
            CancellationToken ct)
        {
            if (!await CanManageReferencesAsync())
            {
                return Forbid();
            }

            return await Execute(
                () => _referenceService
                    .DeleteCategoryAsync(id, ct),

                "Catégorie supprimée.");
        }

        #endregion

        #region Tags

        [HttpPost]
        [ValidateAntiForgeryToken]
        [Admin("AkibaQuiz/Studio/CreateTag")]
        public async Task<IActionResult> CreateTag(
            string name,
            string? color,
            CancellationToken ct)
        {
            if (!await CanManageReferencesAsync())
            {
                return Forbid();
            }

            return await Execute(
                async () =>
                    await _referenceService
                        .CreateTagAsync(name, color, ct),

                "Tag créé.",
                tab: "tags");
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [Admin("AkibaQuiz/Studio/UpdateTag")]
        public async Task<IActionResult> UpdateTag(
            long id,
            string name,
            string? color,
            CancellationToken ct)
        {
            if (!await CanManageReferencesAsync())
            {
                return Forbid();
            }

            return await Execute(
                () => _referenceService
                    .UpdateTagAsync(id, name, color, ct),

                "Tag modifié.",
                tab: "tags");
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [Admin("AkibaQuiz/Studio/DeleteTag")]
        public async Task<IActionResult> DeleteTag(
            long id,
            CancellationToken ct)
        {
            if (!await CanManageReferencesAsync())
            {
                return Forbid();
            }

            return await Execute(
                () => _referenceService
                    .DeleteTagAsync(id, ct),

                "Tag supprimé.",
                tab: "tags");
        }
        #endregion

        #region Authorization

        private Task<bool> CanManageReferencesAsync()
        {
            return _authorizationService.AuthorizeAsync(
                User,
                QuizPermissions.ManageQuizReferences);
        }

        #endregion

        #region Helpers

        private static string NormalizeTab(string? tab)
        {
            return string.Equals(
                tab,
                "tags",
                StringComparison.OrdinalIgnoreCase)
                ? "tags"
                : "categories";
        }
        private async Task<IActionResult> Execute(
            Func<Task> operation,
            string successMessage,
            string tab = "categories")
        {
            try
            {
                await operation();

                TempData["ReferenceNotice"] =
                    successMessage;
            }
            catch (ApiValidationException ex)
            {
                TempData["ReferenceError"] =
                    ex.Message;
            }
            catch (ApiConflictException ex)
            {
                TempData["ReferenceError"] =
                    ex.Message;
            }
            catch (KeyNotFoundException ex)
            {
                TempData["ReferenceError"] =
                    ex.Message;
            }

            return RedirectToAction(
                nameof(Index),
                "QuizReferences",
                new
                {
                    area = "AkibaQuiz.Api",
                    tab = NormalizeTab(tab)
                });
        }

        #endregion
    }
}
