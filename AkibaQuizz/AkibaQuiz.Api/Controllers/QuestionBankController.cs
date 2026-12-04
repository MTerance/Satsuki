using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using AkibaQuiz.Api.Admin.QuestionBank;
using AkibaQuiz.Api.Security;

using AkibaQuiz.Application.Interfaces;
using AkibaQuiz.Application.Interfaces.References;

using AkibaQuiz.Contracts;
using AkibaQuiz.Contracts.Models;
using AkibaQuiz.Contracts.Requests;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using OrchardCore.Admin;

namespace AkibaQuiz.Api.Controllers;

[Authorize]
[ResponseCache(
    Duration = 0,
    Location = ResponseCacheLocation.None,
    NoStore = true)]
public sealed class QuestionBankController(
    IQuestionCatalogService questionCatalogService,
    IReferenceService referenceService,
    IAuthorizationService authorizationService,
    ITagLookupService tagLookupService)
    : Controller
{
    [HttpGet]
    [Admin(
        "AkibaQuizz/Questions",
        "AkibaQuizzQuestionBankIndex")]
    public async Task<IActionResult> Index(
        [FromQuery] QuestionCatalogQuery query,
        CancellationToken ct)
    {
        // ========================================
        // 1. AUTORISATION
        // ========================================

        if (!await authorizationService.AuthorizeAsync(
                User,
                QuizPermissions.ViewQuizCatalog))
        {
            return Forbid();
        }

        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }


        // ========================================
        // 2. RECHERCHE DU CATALOGUE
        // ========================================

        QuestionCatalogPage catalog;

        try
        {
            catalog = await questionCatalogService
                .SearchAsync(query, ct);

            // Corriger une page devenue inexistante.

            if (catalog.TotalPages > 0 &&
                query.Page > catalog.TotalPages)
            {
                query.Page =
                    checked((int)catalog.TotalPages);

                catalog = await questionCatalogService
                    .SearchAsync(query, ct);
            }
            else if (catalog.TotalPages == 0 &&
                     query.Page != 1)
            {
                query.Page = 1;

                catalog = await questionCatalogService
                    .SearchAsync(query, ct);
            }
        }
        catch (ApiValidationException ex)
        {
            ModelState.AddModelError("", ex.Message);

            return BadRequest(ModelState);
        }


        // ========================================
        // 3. CHARGEMENT DES CATEGORIES
        // ========================================

        var categories =
            await referenceService.GetCategoriesAsync(ct);


        // ========================================
        // 4. CHARGEMENT CIBLE DU TAG SELECTIONNE
        // ========================================

        IReadOnlyList<TagModel> selectedTags = [];

        if (query.TagId is long tagId && tagId > 0)
        {
            selectedTags = await tagLookupService
                .GetByIdsAsync(
                    new[] { tagId },
                    ct);
        }


        // ========================================
        // 5. PERMISSIONS METIER
        // ========================================

        bool canManageQuestions =
            await authorizationService.AuthorizeAsync(
                User,
                QuizPermissions.ManageQuizQuestions);

        bool canManageReferences =
            await authorizationService.AuthorizeAsync(
                User,
                QuizPermissions.ManageQuizReferences);


        // ========================================
        // 6. CONSTRUCTION DU VIEWMODEL
        // ========================================

        var model = new QuestionBankIndexVm
        {
            Filters = query,

            Catalog = catalog,

            Categories = categories
                .Select(c => new QuestionBankReferenceVm(
                    c.Id,
                    c.Name))
                .ToList(),

            SelectedTags = selectedTags,

            CanManageQuestions = canManageQuestions,

            CanManageReferences = canManageReferences
        };

        return View(model);
    }
}