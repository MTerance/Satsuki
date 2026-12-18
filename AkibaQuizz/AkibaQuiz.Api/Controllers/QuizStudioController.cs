using AkibaQuiz.Api.Admin;
using AkibaQuiz.Application.Interfaces;
using AkibaQuiz.Contracts;
using AkibaQuiz.Contracts.Models;
using AkibaQuiz.Contracts.Models.Games;
using System.Globalization;
using AkibaQuiz.Application.Interfaces.References;
using AkibaQuiz.Contracts.Requests;
using AkibaQuiz.Api.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using OrchardCore.Admin;
using OrchardCore.Media;
using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
using YesSql.Services;
using AkibaQuiz.Contracts.Models.Media;
using static Azure.Core.HttpHeader;
using System.Security.Claims;

namespace AkibaQuiz.Api.Controllers
{
    [Authorize]
    public sealed class QuizStudioController : Controller
    {
        private readonly IQuestionCatalogService _questionCatalogService;
        private readonly IAuthorizationService _authorizationService;
        private readonly IQuestionService _questionService;
        private readonly IQcmService _qcmService;
        private readonly ITagLookupService _tagLookupService;
        private readonly IMultimodeGameService _multimodeGameService;
        private readonly IMediaCatalogService _mediaCatalogService;

        private readonly IMediaFileStore _mediaFileStore;

        private readonly IReferenceService _referenceService;

        public QuizStudioController(IQuestionService questionService, IQcmService qcmService, IMultimodeGameService multimodeGameService, IReferenceService referenceService, IMediaCatalogService mediaCatalogService, IMediaFileStore mediaFileStore, IQuestionCatalogService questionCatalogService, IAuthorizationService authorizationService, ITagLookupService tagLookupService)
        {
            _questionService = questionService;
            _qcmService = qcmService;
            _referenceService = referenceService;
            _multimodeGameService = multimodeGameService;
            _tagLookupService = tagLookupService;
            _mediaCatalogService = mediaCatalogService;
            _mediaFileStore = mediaFileStore;
            _authorizationService = authorizationService;
            _questionCatalogService = questionCatalogService;
        }

        [HttpGet]
        [Admin("AkibaQuiz/Studio/Index")]
        public async Task<IActionResult> Index(
            [FromQuery] QuestionCatalogQuery query,
            CancellationToken ct)
        {
            if (!await _authorizationService.AuthorizeAsync(
                    User,
                    QuizPermissions.ViewQuizCatalog))
            {
                return Forbid();
            }

            ct.ThrowIfCancellationRequested();

            if (!ModelState.IsValid)
            {
                return BadRequest(ModelState);
            }

            return RedirectToAction(
                "Index",
                "QuestionBank",
                new
                {
                    area = "AkibaQuiz.Api",

                    Text = query.Text,
                    Kind = query.Kind,
                    CategoryId = query.CategoryId,
                    TagId = query.TagId,
                    Page = query.Page,
                    PageSize = query.PageSize
                });
        }

        #region Question Editor
        [HttpGet]
        [Admin("AkibaQuiz/Studio/QuestionEditor")]
        public async Task<IActionResult> QuestionEditor(
            long? id,
            CancellationToken ct)
        {
            if (!await _authorizationService.AuthorizeAsync(
                User,
                QuizPermissions.ManageQuizQuestions))
            {
                return Forbid();
            }

            if (id is <= 0)
            {
                return BadRequest(
                    "Identifiant de question invalide.");
            }

            // ========================================
            // CHARGEMENT DES CATEGORIES
            // ========================================

            var categories = await _referenceService
                .GetCategoriesAsync(ct);


            // ========================================
            // MODE CREATION
            // ========================================

            if (!id.HasValue)
            {
                var model = new QuestionEditorVm
                {
                    Categories = categories
                };

                return View(model);
            }


            // ========================================
            // MODE MODIFICATION
            // ========================================

            var question = await _questionService
                .GetByIdAsync(id.Value, ct);

            if (question is null)
            {
                return NotFound();
            }


            // ========================================
            // IDENTIFIANTS DES TAGS ASSOCIES
            // ========================================

            var tagIds = question.Tags
                .Select(tag => tag.Id)
                .Distinct()
                .ToList();


            // ========================================
            // CHARGEMENT CIBLE
            // ========================================

            var selectedTags = await _tagLookupService
                .GetByIdsAsync(tagIds, ct);


            // ========================================
            // CONSTRUCTION DU VIEWMODEL
            // ========================================

            var editorModel = new QuestionEditorVm
            {
                Id = question.Id,

                Question = question.Question,

                Answer = question.Answer,

                IdCategory = question.IdCategory,

                Categories = categories,

                TagsIds = tagIds,

                SelectedTags = selectedTags,

                ExistingMedia = question.Medias
            };

            return View(editorModel);
        }
        [Admin("AkibaQuiz/Studio/SaveQuestion")]
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SaveQuestion(QuestionEditorVm input, CancellationToken ct)
        {
            if (!await _authorizationService.AuthorizeAsync(
                User,
                QuizPermissions.ManageQuizQuestions))
            {
                return Forbid();
            }

            input.Question = input.Question?.Trim() ?? "";
            input.Answer = input.Answer?.Trim() ?? "";

            if (string.IsNullOrWhiteSpace(input.Question) ||
                input.Question.Length < 3)
            {
                ModelState.AddModelError(
                    nameof(input.Question),
                    "L'énoncé doit contenir au moins 3 caractères.");
            }

            if (string.IsNullOrWhiteSpace(input.Answer))
            {
                ModelState.AddModelError(
                    nameof(input.Answer),
                    "La réponse est obligatoire.");
            }

            if (input.Id is <= 0)
                return BadRequest();

            // ========================================
            // VALIDATION DE LA CATEGORIE
            // ========================================

            input.Categories = await _referenceService
                .GetCategoriesAsync(ct);

            if (!input.Categories.Any(
                category => category.Id == input.IdCategory))
            {
                ModelState.AddModelError(
                    nameof(input.IdCategory),
                    "Catégorie inexistante.");
            }


            // ========================================
            // NORMALISATION DES IDENTIFIANTS
            // ========================================

            var tagIds = (input.TagsIds ?? [])
                .Distinct()
                .ToList();


            // ========================================
            // CHARGEMENT CIBLE DES TAGS
            // ========================================

            input.SelectedTags = await _tagLookupService
                .GetByIdsAsync(tagIds, ct);


            // ========================================
            // VALIDATION DE LEUR EXISTENCE
            // ========================================

            var existingTagIds = input.SelectedTags
                .Select(tag => tag.Id)
                .ToHashSet();

            if (tagIds.Any(id =>
                id <= 0 || !existingTagIds.Contains(id)))
            {
                ModelState.AddModelError(
                    nameof(input.TagsIds),
                    "Un ou plusieurs tags sont invalides.");
            }


            // ========================================
            // RESTITUTION DE LA SELECTION VALIDE
            // ========================================

            input.TagsIds = input.SelectedTags
                .Select(tag => tag.Id)
                .ToList();

            var existing = input.Id.HasValue
                ? await _questionService.GetByIdAsync(input.Id.Value, ct)
                : null;

            if (input.Id.HasValue && existing is null)
                return NotFound();

            input.ExistingMedia = existing?.Medias ?? [];

            if (!ModelState.IsValid)
                return View("QuestionEditor", input);

            try
            {
                // Transformer les sélections Orchard en IdMedia.
                var mediaAssociations = await ResolveMediaSelectionsAsync(
                    input.MediaAssociationsJson,
                    existing?.Medias ?? [],
                    ct);

                var request = new SaveQuestionAnswerRequest
                {
                    Question = input.Question,
                    Answer = input.Answer,
                    IdCategory = input.IdCategory,
                    TagIds = tagIds,

                    Medias = mediaAssociations
                };

                await _questionService.SaveAsync(
                    input.Id,
                    request,
                    GetAuditActor(),
                    ct);
                TempData["Notice"] = "Question enregistrée.";

                return RedirectToAction(
                    "Index",
                    "QuestionBank",
                    new
                    {
                        area = "AkibaQuiz.Api"
                    });
            }
            catch (ApiValidationException ex)
            {
                ModelState.AddModelError("", ex.Message);
            }
            catch (ApiConflictException ex)
            {
                ModelState.AddModelError("", ex.Message);
            }

            return View("QuestionEditor", input);
        }
        #endregion

        #region QCM Editor

        [Admin("AkibaQuiz/Studio/QcmEditor")]
        [HttpGet]
        public async Task<IActionResult> QcmEditor(
            long? id,
            CancellationToken ct)
        {
            if (!await _authorizationService.AuthorizeAsync(
                User,
                QuizPermissions.ManageQuizQuestions))
            {
                return Forbid();
            }

            if (id is <= 0)
            {
                return BadRequest("Identifiant de QCM invalide.");
            }

            var model = new QcmEditorVm();

            if (id.HasValue)
            {
                var qcm = await _qcmService.GetByIdAsync(
                    id.Value,
                    ct);

                if (qcm is null)
                {
                    return NotFound();
                }

                model = new QcmEditorVm
                {
                    Id = qcm.Id,
                    Question = qcm.Question,

                    Answers = qcm.Answers
                        .Select(a => new QcmAnswerEditorVm
                        {
                            Answer = a.Answer,
                            IsTrue = a.IsTrue
                        })
                        .ToList(),

                    IdCategory = qcm.IdCategory,

                    TagIds = qcm.Tags
                        .Select(t => t.Id)
                        .ToList(),

                    ExistingMedias = qcm.Medias
                };
            }
            await FillQcmReferenceAsync(model, ct);
            return View(model);
        }

        [Admin("AkibaQuiz/Studio/SaveQcm")]
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SaveQcm(QcmEditorVm input, CancellationToken ct)
        {
            if (!await _authorizationService.AuthorizeAsync(
                User,
                QuizPermissions.ManageQuizQuestions))
            {
                return Forbid();
            }

            if (input.Id is <= 0)
            {
                return BadRequest("Identifiant de QCM invalide.");
            }

            input.Question = input.Question?.Trim() ?? "";
            if (string.IsNullOrWhiteSpace(input.Question) ||
                input.Question.Length < 3)
            {
                ModelState.AddModelError(
                    nameof(input.Question),
                    "L'énoncé doit contenir au moins 3 caractères.");
            }
            if (input.Answers.Count < 2)
            {
                ModelState.AddModelError(
                    nameof(input.Answers),
                    "Au moins deux réponses sont requises.");
            }
            if (!input.Answers.Any(a => a.IsTrue))
            {
                ModelState.AddModelError(
                    nameof(input.Answers),
                    "Au moins une réponse correcte est requise.");
            }
            var validAnswers = input.Answers
                .Where(a => !string.IsNullOrWhiteSpace(a.Answer))
                .Select(a => new SaveQcmPropositionRequest
                {
                    Answer = a.Answer!.Trim(),
                    IsTrue = a.IsTrue
                }).ToList();

            if (input.Answers.Any(a =>
                a.IsTrue && string.IsNullOrWhiteSpace(a.Answer)))
            {
                ModelState.AddModelError(
                    nameof(input.Answers),
                    "Une réponse vide ne peut pas être correcte.");
            }

            if (validAnswers.Count is < 2 or > 8)
            {
                ModelState.AddModelError(
                    nameof(input.Answers),
                    "Le QCM doit contenir entre 2 et 8 réponses.");
            }

            if (!validAnswers.Any(a => a.IsTrue))
            {
                ModelState.AddModelError(
                    nameof(input.Answers),
                    "Au moins une réponse doit être correcte.");
            }

            // ========================================
            // NORMALISATION DES IDENTIFIANTS DE TAGS
            // ========================================

            var tagIds = (input.TagIds ?? [])
                .Distinct()
                .ToList();

            // Ne transmettre que les identifiants positifs
            // au service de recherche.

            input.TagIds = tagIds
                .Where(id => id > 0)
                .ToList();


            // ========================================
            // CHARGEMENT CIBLE DES REFERENTIELS
            // ========================================

            await FillQcmReferenceAsync(input, ct);


            // ========================================
            // VALIDATION DE LA CATEGORIE
            // ========================================

            if (!input.Categories.Any(
                category => category.Id == input.IdCategory))
            {
                ModelState.AddModelError(
                    nameof(input.IdCategory),
                    "Catégorie inexistante.");
            }


            // ========================================
            // VALIDATION DES IDENTIFIANTS DE TAGS
            // ========================================

            var existingTagIds = input.SelectedTags
                .Select(tag => tag.Id)
                .ToHashSet();

            if (tagIds.Any(id =>
                id <= 0 || !existingTagIds.Contains(id)))
            {
                ModelState.AddModelError(
                    nameof(input.TagIds),
                    "Un ou plusieurs tags sont invalides.");
            }


            // ========================================
            // RESTITUTION DES TAGS VALIDES
            // ========================================

            input.TagIds = input.SelectedTags
                .Select(tag => tag.Id)
                .ToList();


            // ========================================
            // RECUPERATION DU QCM EXISTANT
            // ========================================

            var previousQcm = input.Id.HasValue
                ? await _qcmService.GetByIdAsync(
                    input.Id.Value,
                    ct)
                : null;

            if (input.Id.HasValue && previousQcm is null)
            {
                return NotFound();
            }


            // ========================================
            // RESTAURATION DES MEDIAS
            // ========================================

            input.ExistingMedias =
                previousQcm?.Medias ?? [];


            // ========================================
            // VALIDATION FINALE
            // ========================================

            if (!ModelState.IsValid)
            {
                return View("QcmEditor", input);
            }

            try
            {
                var mediaAssociations =
                    await ResolveMediaSelectionsAsync(
                        input.MediaAssociationsJson,
                        previousQcm?.Medias ?? [],
                        ct);

                var request = new SaveQcmRequest
                {
                    Question = input.Question,
                    Answers = validAnswers,
                    IdCategory = input.IdCategory,
                    TagIds = tagIds,

                    Medias = mediaAssociations
                };

                await _qcmService.SaveAsync(
                    input.Id,
                    request,
                    GetAuditActor(),
                    ct);

                TempData["Notice"] = "QCM enregistré.";

                return RedirectToAction(
                   "Index",
                   "QuestionBank",
                   new
                   {
                       area = "AkibaQuiz.Api"
                   });
            }
            catch (ApiValidationException ex)
            {
                ModelState.AddModelError("", ex.Message);
            }
            catch (ApiConflictException ex)
            {
                ModelState.AddModelError("", ex.Message);
            }

            return View("QcmEditor", input);
        }
        private async Task FillQcmReferenceAsync(
            QcmEditorVm model,
            CancellationToken ct)
        {
            // ========================================
            // CATEGORIES
            // ========================================

            model.Categories = await _referenceService
                .GetCategoriesAsync(ct);


            // ========================================
            // CHARGEMENT CIBLE DES TAGS
            // ========================================

            model.SelectedTags = await _tagLookupService
                .GetByIdsAsync(model.TagIds ?? [], ct);


            // ========================================
            // EMPLACEMENTS DES PROPOSITIONS
            // ========================================

            model.Answers ??= new List<QcmAnswerEditorVm>();

            while (model.Answers.Count < 8)
            {
                model.Answers.Add(
                    new QcmAnswerEditorVm());
            }
        }
        #endregion

        #region Game Editor


        [Admin("AkibaQuiz/Studio/GameEditor")]
        [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
        [HttpGet]
        public async Task<IActionResult> GameEditor(
            long? id,
            CancellationToken ct)
        {
            if (!await _authorizationService.AuthorizeAsync(
                User,
                QuizPermissions.ManageQuizGames))
            {
                return Forbid();
            }

            var model = new GameEditorVm
            {
                Categories = await _referenceService
                    .GetCategoriesAsync(ct)
            };

            if (id.HasValue)
            {
                if (id.Value <= 0)
                    return BadRequest("Identifiant de Game invalide.");

                GameDraft? draft;
                try
                {
                    draft = await _multimodeGameService.GetByIdAsync(id.Value, ct);
                }
                catch (ApiConflictException ex)
                {
                    return Conflict(ex.Message);
                }

                if (draft is null)
                    return NotFound();

                if (draft.Game.IsArchived)
                    return Conflict("Un jeu archivé ne peut pas être modifié.");

                if (draft.Game.ModeTag != GameModeTags.Arcade || draft.Arcade is null)
                    return BadRequest("Ce jeu n'est pas un quiz Arcade.");

                model.Id = draft.Game.Id;
                model.Name = draft.Game.Name;
                model.Revision = draft.Game.DraftRevision.ToString(CultureInfo.InvariantCulture);
                model.MinimumPlayers = draft.Common.MinimumPlayers;
                model.MaximumPlayers = draft.Common.MaximumPlayers;
                model.SessionTimeLimitSeconds = draft.Common.SessionTimeLimitSeconds;

                var entries = draft.Arcade.Rounds
                    .SelectMany(r => r.Questions)
                    .ToList();

                // Ne garder que les identifiants des
                // questions utilisées par CE Game.
                var qaIds = entries
                    .Where(q => q.IdQuestionAnswer is > 0)
                    .Select(q => q.IdQuestionAnswer!.Value);

                var qcmIds = entries
                    .Where(q => q.IdQCMQuestion is > 0)
                    .Select(q => q.IdQCMQuestion!.Value);

                var labels = await _questionCatalogService
                    .GetLabelsByIdsAsync(qaIds, qcmIds, ct);

                var labelLookup = labels.ToDictionary(
                    x => (x.Type, x.Id),
                    x => x.Question);

                foreach (var round in draft.Arcade.Rounds
                    .OrderBy(r => r.Position)
                    .ThenBy(r => r.Id))
                {
                    var roundVm = new GameRoundEditorVm
                    {
                        Id = round.Id,
                        Position = model.Rounds.Count + 1
                    };

                    foreach (var entry in round.Questions
                        .OrderBy(q => q.Position)
                        .ThenBy(q => q.Id))
                    {
                        bool isQa =
                            entry.IdQuestionAnswer is > 0;

                        bool isQcm =
                            entry.IdQCMQuestion is > 0;

                        if (isQa == isQcm ||
                            entry.IdListQuestionsAnswers.HasValue)
                        {
                            return Conflict(
                                $"Référence invalide : {entry.Id}");
                        }

                        string type = isQa
                            ? "QuestionAnswer"
                            : "QCM";

                        long questionId = isQa
                            ? entry.IdQuestionAnswer!.Value
                            : entry.IdQCMQuestion!.Value;

                        if (!labelLookup.TryGetValue(
                            (type, questionId),
                            out var label))
                        {
                            return Conflict(
                                $"Question introuvable : " +
                                $"{type} #{questionId}");
                        }

                        roundVm.Questions.Add(
                            new GameQuestionEditorVm
                            {
                                Id = entry.Id,
                                Position = entry.Position,
                                TypeQuestion = type,

                                QuestionId = isQa
                                    ? questionId
                                    : null,

                                QcmQuestionId = isQcm
                                    ? questionId
                                    : null,

                                Label = label
                            });
                    }

                    roundVm.QuestionCount =
                        roundVm.Questions.Count;

                    model.Rounds.Add(roundVm);
                }
            }

            // Le modèle reste compatible avec l'éditeur
            // de manches existant.
            if (model.Rounds.Count == 0)
            {
                model.Rounds.Add(new GameRoundEditorVm
                {
                    Position = 1,
                    QuestionCount = 0
                });
            }

            return View(model);
        }

        [Admin("AkibaQuiz/Studio/SaveGame")]
        [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SaveGame([FromForm] GameSaveFormVm gameSave, CancellationToken ct)
        {
            if (!await _authorizationService.AuthorizeAsync(
                User,
                QuizPermissions.ManageQuizGames))
            {
                return Forbid();
            }

            if (!ModelState.IsValid)
                return BadRequest(ModelState);
            if (gameSave.Id is <= 0)
                return BadRequest(new { error = "Id invalide." });

            if (string.IsNullOrWhiteSpace(gameSave.Payload))
            {
                return BadRequest(new { error = "Aucun payload reçu." });
            }

            SaveGameRequest? input;

            try
            {
                input = JsonSerializer.Deserialize<SaveGameRequest>(gameSave.Payload,
                    new JsonSerializerOptions(JsonSerializerDefaults.Web));
            }
            catch (JsonException)
            {
                return BadRequest(new { error = "Payload invalide." });
            }

            if (input is null)
            {
                return BadRequest(new
                {
                    error = "Aucune composition de Game reçue."
                });
            }

            var name = input?.Name?.Trim() ?? "";

            if (name.Length < 2)
            {
                return BadRequest(new { error = "Le nom du jeu doit contenir au moins 2 caractères." });
            }

            if (input?.Rounds is null || input.Rounds.Count == 0)
                return BadRequest(new { error = "Le jeu doit contenir au moins un tour." });
            if (gameSave.MinimumPlayers is null || gameSave.MaximumPlayers is null)
                return BadRequest(new { error = "Le nombre de joueurs est obligatoire." });

            long? expectedRevision = null;
            if (gameSave.Id.HasValue)
            {
                if (!long.TryParse(gameSave.Revision, NumberStyles.None,
                        CultureInfo.InvariantCulture, out var revision) || revision <= 0)
                    return Conflict(new { error = "Révision invalide. Rechargez la page avant de continuer." });

                expectedRevision = revision;
            }
            else if (!string.IsNullOrEmpty(gameSave.Revision))
            {
                return BadRequest(new { error = "Une création ne doit pas contenir de révision." });
            }

            var request = new SaveGameRequest
            {
                Name = name
            };

            for (int i = 0; i < input.Rounds.Count; i++)
            {
                var round = input.Rounds[i];

                if (round is null ||
                    round.Position != i + 1 ||
                    round.Questions is null ||
                    round.Questions.Count == 0)
                {
                    return BadRequest(new { error = $"Le tour {i + 1} est invalide." });
                }

                var newRound = new SaveGameRoundRequest { Position = i + 1 };

                var seen = new HashSet<(string Type, long Id)>();

                for (int j = 0; j < round.Questions.Count; j++)
                {
                    var question = round.Questions[j];

                    if (question is null ||
                        question.Position != j + 1)
                    {
                        return BadRequest(new { error = $"La question {j + 1} du tour {i + 1} est invalide." });
                    }

                    bool isQa = question.IdQuestionAnswer is > 0;
                    bool isQcm = question.IdQCMQuestion is > 0;

                    if (isQa == isQcm ||
                        question.IdQuestionAnswer is <= 0 ||
                        question.IdQCMQuestion is <= 0 ||
                        question.IdListQuestionsAnswers.HasValue)
                    {
                        return BadRequest(new { error = $"La question {j + 1} du tour {i + 1} doit être soit une question à réponse ouverte, soit une question QCM." });
                    }

                    string type = isQa ? "QuestionAnswer" : "QCM";

                    long id = isQa ? question.IdQuestionAnswer!.Value : question.IdQCMQuestion!.Value;

                    if (!seen.Add((type, id)))
                    {
                        return BadRequest(new { error = $"La question {j + 1} du tour {i + 1} est dupliquée." });
                    }

                    newRound.Questions.Add(
                        new SaveRoundQuestionRequest
                        {
                            Position = j + 1,
                            IdQuestionAnswer = isQa ? id : (long?)null,
                            IdQCMQuestion = isQcm ? id : (long?)null
                        });
                }
                request.Rounds.Add(newRound);
            }
            try
            {
                // The repository checks mode, archive state and numeric revision
                // atomically in the same transaction as the write.
                var saved = await _multimodeGameService.SaveAsync(
                    gameSave.Id,
                    new SaveMultimodeGameRequest
                    {
                        Name = request.Name,
                        ModeTag = GameModeTags.Arcade,
                        ExpectedDraftRevision = expectedRevision,
                        Common = new CommonGameConfiguration
                        {
                            MinimumPlayers = gameSave.MinimumPlayers.Value,
                            MaximumPlayers = gameSave.MaximumPlayers.Value,
                            SessionTimeLimitSeconds = gameSave.SessionTimeLimitSeconds
                        },
                        Arcade = new SaveArcadeConfiguration { Rounds = request.Rounds }
                    },
                    GetAuditActor(),
                    ct);

                return Ok(new
                {
                    id = saved.Game.Id,
                    redirectUrl = Url.Action(
                        "GameEditor",
                        "QuizStudio",
                        new
                        {
                            area = "AkibaQuiz.Api",
                            id = saved.Game.Id
                        })
                });
            }
            catch (ApiValidationException ex)
            {
                return BadRequest(new { error = ex.Message });
            }
            catch (ApiConflictException ex)
            {
                return Conflict(new { error = ex.Message });
            }
            catch (KeyNotFoundException)
            {
                return NotFound(new
                {
                    error = "Le Game n'existe plus."
                });
            }
            catch (SqliteException ex) when (ex.SqliteErrorCode == 19)
            {
                return Conflict(new
                {
                    error = "Contrainte SQLite : une référence n'est plus valide."
                });
            }
        }


        #endregion

        [Admin("AkibaQuiz/Studio/GameQuestionSearch")]
        [HttpGet]
        public async Task<IActionResult> GameQuestionSearch([FromQuery] QuestionCatalogQuery query,
            CancellationToken ct)
        {
            if (!await _authorizationService.AuthorizeAsync(
                User, QuizPermissions.ManageQuizGames))
            {
                return Forbid();
            }

            if (!ModelState.IsValid)
                return BadRequest(ModelState);

            try
            {
                var page = await _questionCatalogService
                    .SearchAsync(query, ct);

                return Json(new
                {
                    items = page.Items.Select(q => new
                    {
                        id = q.Id,
                        type = q.Type,
                        question = q.Question,
                        categoryName = q.CategoryName
                    }),
                    totalCount = page.TotalCount,
                    page = page.Page,
                    pageSize = page.PageSize,
                    totalPages = page.TotalPages
                });
            }
            catch (ApiValidationException ex)
            {
                return BadRequest(new
                {
                    error = ex.Message
                });
            }
        }

        #region Private methods

        private async Task<List<SaveMediaAssociationRequest>>
    ResolveMediaSelectionsAsync(
        string? json,
        IReadOnlyList<QuizMediaModel> existingMedias,
        CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(json))
                throw new ApiValidationException(
                    "La liste des médias est absente.");

            List<MediaSelectionVm>? selected;

            try
            {
                selected = JsonSerializer.Deserialize<List<MediaSelectionVm>>(
                    json,
                    new JsonSerializerOptions(JsonSerializerDefaults.Web));
            }
            catch (JsonException)
            {
                throw new ApiValidationException(
                    "Le JSON des médias est invalide.");
            }

            if (selected is null || selected.Count > QuizMediaRules.MaxAssociations)
            {
                throw new ApiValidationException(
                    $"Liste de médias invalide " +
                    $"(maximum {QuizMediaRules.MaxAssociations} associations).");
            }

            var previousIds = existingMedias
                .Select(m => m.IdMedia)
                .ToHashSet();

            // Première passe : vérifier toutes les entrées
            // avant de créer une référence dans Medias.
            var validated = new List<(MediaSelectionVm Item, string? Kind)>();

            foreach (var item in selected)
            {
                if (item is null)
                    throw new ApiValidationException(
                        "Association média invalide.");



                if (!QuizMediaRules.IsSupportedPhase(item.TypeDisplay))
                {
                    throw new ApiValidationException(
                        $"Phase média inconnue : {item.TypeDisplay}");
                }

                if (item.IdMedia.HasValue)
                {
                    if (item.IdMedia.Value <= 0 ||
                        !previousIds.Contains(item.IdMedia.Value))
                    {
                        throw new ApiValidationException(
                            "Référence média existante non autorisée.");
                    }

                    validated.Add((item, null));
                    continue;
                }

                var path = item.Path?.Trim() ?? "";

                // Accepter uniquement les chemins relatifs Orchard.
                if (string.IsNullOrWhiteSpace(path) ||
                    path.Length > 512 ||
                    path.Contains('\\') ||
                    path.Contains(':') ||
                    path.Contains('?') ||
                    path.Contains('#') ||
                    path.Split('/').Any(
                        part => part is "" or "." or ".."))
                {
                    throw new ApiValidationException(
                        "Chemin média Orchard invalide.");
                }

                string kind = QuizMediaRules.GetMediaType(path)
                    ?? throw new ApiValidationException(
                        "Format média non pris en charge.");

                var file = await _mediaFileStore.GetFileInfoAsync(path);

                if (file is null || file.IsDirectory)
                    throw new ApiValidationException(
                        $"Fichier Orchard introuvable : {path}");

                item.Path = path;
                validated.Add((item, kind));
            }

            // Deuxième passe : résoudre les identifiants métier.
            var result = new List<SaveMediaAssociationRequest>();
            var seen = new HashSet<(long Id, string Phase)>();

            foreach (var (item, kind) in validated)
            {
                long idMedia = item.IdMedia ??
                    await _mediaCatalogService.ResolveOrCreateAsync(
                        item.Path!,
                        kind!,
                        ct);

                if (!seen.Add((idMedia, item.TypeDisplay)))
                {
                    throw new ApiValidationException(
                        "Le même média est associé deux fois " +
                        "à la même phase.");
                }

                result.Add(new SaveMediaAssociationRequest
                {
                    IdMedia = idMedia,
                    TypeDisplay = item.TypeDisplay
                });
            }

            return result;
        }

        private string GetAuditActor()
        {
            return User.Identity?.Name
                ?? User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? "UnknownAuthenticatedUser";
        }

        private Task<bool> CanViewCatalogAsync()
        {
            return _authorizationService.AuthorizeAsync(
                User,
                QuizPermissions.ViewQuizCatalog);
        }

        private Task<bool> CanManageQuestionsAsync()
        {
            return _authorizationService.AuthorizeAsync(
                User,
                QuizPermissions.ManageQuizQuestions);
        }

        private Task<bool> CanManageGamesAsync()
        {
            return _authorizationService.AuthorizeAsync(
                User,
                QuizPermissions.ManageQuizGames);
        }


        #endregion
    }
}
