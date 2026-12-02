using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AkibaQuiz.Api.Admin.QuestionBank;
using AkibaQuiz.Api.Security;
using AkibaQuiz.Application.Interfaces;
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
    IAuthorizationService authorizationService)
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

        var categories =
            await referenceService.GetCategoriesAsync(ct);

        var tags =
            await referenceService.GetTagsAsync(ct);

        bool canManageQuestions =
            await authorizationService.AuthorizeAsync(
                User,
                QuizPermissions.ManageQuizQuestions);

        bool canManageReferences =
            await authorizationService.AuthorizeAsync(
                User,
                QuizPermissions.ManageQuizReferences);

        var model = new QuestionBankIndexVm
        {
            Filters = query,

            Catalog = catalog,

            Categories = categories
                .Select(c => new QuestionBankReferenceVm(
                    c.Id,
                    c.Name))
                .ToList(),

            Tags = tags
                .Select(t => new QuestionBankReferenceVm(
                    t.Id,
                    t.Name))
                .ToList(),

            CanManageQuestions = canManageQuestions,

            CanManageReferences = canManageReferences
        };

        return View(model);
    }
}