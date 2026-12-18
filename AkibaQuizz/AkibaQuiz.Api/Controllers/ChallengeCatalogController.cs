using System.Globalization;
using AkibaQuiz.Api.Admin.Challenges;
using AkibaQuiz.Api.Security;
using AkibaQuiz.Application.Interfaces;
using AkibaQuiz.Contracts;
using AkibaQuiz.Contracts.Models;
using AkibaQuiz.Contracts.Models.Challenges;
using AkibaQuiz.Contracts.Requests;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OrchardCore.Admin;

namespace AkibaQuiz.Api.Controllers;

[Authorize]
[ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class ChallengeCatalogController(
    IChallengeService challenges, IQuestionCatalogService questions,
    IQuestionService qaService, IQcmService qcmService,
    IAuthorizationService authorization) : Controller
{
    private Task<bool> CanManageAsync()
        => authorization.AuthorizeAsync(User, QuizPermissions.ManageQuizGames);

    [HttpGet]
    [Admin("AkibaQuizz/Challenges", "AkibaQuizzChallengeCatalog")]
    public async Task<IActionResult> Index([FromQuery] ChallengeSearchQuery query, CancellationToken ct)
    {
        if (!await authorization.AuthorizeAsync(User, QuizPermissions.ViewQuizCatalog))
            return Forbid();
        if (!ModelState.IsValid) return BadRequest(ModelState);

        try
        {
            var result = await challenges.SearchAsync(query, ct);
            if (query.Page > Math.Max(1L, result.TotalPages))
            {
                query.Page = checked((int)Math.Max(1L, result.TotalPages));
                result = await challenges.SearchAsync(query, ct);
            }
            return View(new ChallengeCatalogVm
            {
                Filters = query, Results = result, Types = await challenges.GetTypesAsync(ct),
                CanManage = await CanManageAsync(),
                CanViewAudit = await authorization.AuthorizeAsync(User, QuizPermissions.ViewQuizAudit)
            });
        }
        catch (ApiValidationException ex) { return BadRequest(ex.Message); }
        catch (ApiConflictException ex) { return Conflict(ex.Message); }
    }

    [HttpGet]
    [Admin("AkibaQuizz/Challenges/Edit", "AkibaQuizzChallengeEdit")]
    public async Task<IActionResult> Edit(long? id, CancellationToken ct)
    {
        if (!await CanManageAsync()) return Forbid();
        if (!ModelState.IsValid || id is <= 0) return BadRequest("Identifiant invalide.");

        try
        {
            ChallengeEditVm form;
            if (id is null)
            {
                form = new ChallengeEditVm
                {
                    TypeCode = ChallengeTypeCodes.QuestionAnswer, Arcade = true, Rush = true, Quest = true
                };
            }
            else
            {
                var draft = await challenges.GetByIdAsync(id.Value, ct);
                if (draft is null) return NotFound();
                form = new ChallengeEditVm
                {
                    Id = draft.Challenge.Id, ExpectedRevision = draft.Challenge.Revision,
                    Name = draft.Challenge.Name, TypeCode = draft.Challenge.TypeCode,
                    Arcade = draft.Challenge.ModeTags.Contains(GameModeTags.Arcade),
                    Rush = draft.Challenge.ModeTags.Contains(GameModeTags.Rush),
                    Quest = draft.Challenge.ModeTags.Contains(GameModeTags.Quest),
                    IsArchived = draft.Challenge.IsArchived,
                    SourceKind = draft.IdQuestionAnswer.HasValue ? "QuestionAnswer" :
                        draft.IdQCMQuestion.HasValue ? "QCM" : null,
                    SourceId = draft.IdQuestionAnswer ?? draft.IdQCMQuestion,
                    IdMedia = draft.IdMedia, BaseChallengeId = draft.BaseChallengeId,
                    EstimationPrompt = draft.Estimation?.Prompt, ExpectedValue = draft.Estimation?.ExpectedValue?.ToString(CultureInfo.InvariantCulture),
                    Tolerance = draft.Estimation?.Tolerance?.ToString(CultureInfo.InvariantCulture), Unit = draft.Estimation?.Unit,
                    VideoStartSeconds = draft.Video?.StartSeconds?.ToString(CultureInfo.InvariantCulture),
                    VideoEndSeconds = draft.Video?.EndSeconds?.ToString(CultureInfo.InvariantCulture)
                };
            }
            form.Types = await challenges.GetTypesAsync(ct);
            return View(form);
        }
        catch (ApiConflictException ex) { return Conflict(ex.Message); }
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Admin("AkibaQuizz/Challenges/Save", "AkibaQuizzChallengeSave")]
    public async Task<IActionResult> Save([FromForm] ChallengeEditVm form, CancellationToken ct)
    {
        if (!await CanManageAsync()) return Forbid();
        if (!ModelState.IsValid) return await InvalidFormAsync(form, "Vérifiez les champs.", ct);

        try
        {
            if (form.SourceKind is not (null or "" or "QuestionAnswer" or "QCM"))
                throw new ApiValidationException("Type de question source inconnu.");
            if (form.SourceId.HasValue && string.IsNullOrEmpty(form.SourceKind))
                throw new ApiValidationException("Choisir le type de question source.");

            var modes = new List<string>();
            if (form.Arcade) modes.Add(GameModeTags.Arcade);
            if (form.Rush) modes.Add(GameModeTags.Rush);
            if (form.Quest) modes.Add(GameModeTags.Quest);

            var request = new SaveChallengeRequest
            {
                Name = form.Name, TypeCode = form.TypeCode, ExpectedRevision = form.ExpectedRevision,
                IsArchived = form.IsArchived, ModeTags = modes,
                IdQuestionAnswer = form.SourceKind == "QuestionAnswer" ? form.SourceId : null,
                IdQCMQuestion = form.SourceKind == "QCM" ? form.SourceId : null,
                IdMedia = form.IdMedia, BaseChallengeId = form.BaseChallengeId,
                Estimation = form.TypeCode == ChallengeTypeCodes.Estimation ||
                    !string.IsNullOrWhiteSpace(form.ExpectedValue) || !string.IsNullOrWhiteSpace(form.Tolerance) ||
                    !string.IsNullOrWhiteSpace(form.EstimationPrompt) || !string.IsNullOrWhiteSpace(form.Unit)
                    ? new EstimationConfiguration
                    {
                        Prompt = form.EstimationPrompt ?? "", ExpectedValue = ParseNumber(form.ExpectedValue),
                        Tolerance = ParseNumber(form.Tolerance), Unit = form.Unit
                    } : null,
                Video = form.TypeCode == ChallengeTypeCodes.VideoExtract ||
                    !string.IsNullOrWhiteSpace(form.VideoStartSeconds) || !string.IsNullOrWhiteSpace(form.VideoEndSeconds)
                    ? new VideoExtractConfiguration
                    {
                        StartSeconds = ParseNumber(form.VideoStartSeconds), EndSeconds = ParseNumber(form.VideoEndSeconds)
                    } : null
            };

            var result = await challenges.SaveAsync(form.Id, request, ct);
            return RedirectToAction(nameof(Edit), new { area = "AkibaQuiz.Api", id = result.Challenge.Id });
        }
        catch (ApiValidationException ex) { return await InvalidFormAsync(form, ex.Message, ct); }
        catch (ApiConflictException ex) { return Conflict(ex.Message + " Rechargez le formulaire."); }
        catch (KeyNotFoundException) { return NotFound(); }
    }

    // Accept both French and invariant decimal notation, but never grouping
    // separators or exponents (ambiguous editorial input).
    private static decimal? ParseNumber(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        if (!decimal.TryParse(value.Trim().Replace(',', '.'),
                NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out var number))
            throw new ApiValidationException("Nombre décimal invalide.");
        return number;
    }

    private async Task<ViewResult> InvalidFormAsync(ChallengeEditVm form, string error, CancellationToken ct)
    {
        ModelState.AddModelError("", error);
        form.Types = await challenges.GetTypesAsync(ct);
        var view = View("Edit", form);
        view.StatusCode = 400;
        return view;
    }

    [HttpGet]
    [Admin("AkibaQuizz/Challenges/QuestionLookup", "AkibaQuizzChallengeQuestionLookup")]
    public async Task<IActionResult> QuestionLookup([FromQuery] QuestionCatalogQuery query, CancellationToken ct)
    {
        if (!await CanManageAsync()) return Forbid();
        if (!ModelState.IsValid) return BadRequest(ModelState);
        try { return Json(await questions.SearchAsync(query, ct)); }
        catch (ApiValidationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [HttpGet]
    [Admin("AkibaQuizz/Challenges/BaseLookup", "AkibaQuizzChallengeBaseLookup")]
    public async Task<IActionResult> BaseLookup(string? text, int page, CancellationToken ct)
    {
        if (!await CanManageAsync()) return Forbid();
        if (!ModelState.IsValid) return BadRequest(ModelState);
        try
        {
            return Json(await challenges.SearchAsync(new ChallengeSearchQuery
            {
                Text = text, Page = page, PageSize = 20, BaseOnly = true, Status = "active"
            }, ct));
        }
        catch (ApiValidationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [HttpGet]
    [Admin("AkibaQuizz/Challenges/VideoLookup", "AkibaQuizzChallengeVideoLookup")]
    public async Task<IActionResult> VideoLookup(string kind, long id, CancellationToken ct)
    {
        if (!await CanManageAsync()) return Forbid();
        if (!ModelState.IsValid || id <= 0 || kind is not ("QuestionAnswer" or "QCM"))
            return BadRequest("Référence de question invalide.");

        List<QuizMediaModel>? medias = kind == "QuestionAnswer"
            ? (await qaService.GetByIdAsync(id, ct))?.Medias
            : (await qcmService.GetByIdAsync(id, ct))?.Medias;
        if (medias is null) return NotFound();
        var result = medias.Where(m => string.Equals(m.TypeMediaName.Trim(), "Video", StringComparison.OrdinalIgnoreCase)
                && m.TypeDisplay is "BeforeQuestion" or "DuringQuestion")
            .GroupBy(m => m.IdMedia).Select(g => new { id = g.Key, filename = g.First().Filename }).ToList();
        return Json(result);
    }
}
