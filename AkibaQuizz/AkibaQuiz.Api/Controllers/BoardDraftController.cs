using System.Security.Claims;
using AkibaQuiz.Api.Admin;
using AkibaQuiz.Api.Security;
using AkibaQuiz.Application.Interfaces;
using AkibaQuiz.Contracts;
using AkibaQuiz.Contracts.Models;
using AkibaQuiz.Contracts.Models.Games;
using AkibaQuiz.Contracts.Requests;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using OrchardCore.Admin;

namespace AkibaQuiz.Api.Controllers;

[Authorize]
[ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class BoardDraftController(
    IMultimodeGameService games,
    IAuthorizationService authorizationService) : Controller
{
    private static bool IsBoardMode(string? mode) =>
        mode is GameModeTags.Rush or GameModeTags.Quest;

    [HttpGet]
    [Admin("AkibaQuiz/Studio/BoardDraft", "AkibaQuizzBoardDraftEdit")]
    public async Task<IActionResult> Edit(long? id, string? modeTag, CancellationToken ct, bool panel = false)
    {
        if (!await authorizationService.AuthorizeAsync(User, QuizPermissions.ManageQuizGames))
            return Forbid();

        if (!ModelState.IsValid || id is <= 0)
            return BadRequest("Identifiant invalide.");

        if (id is null)
        {
            if (panel) return BadRequest();
            if (!IsBoardMode(modeTag))
                return BadRequest("Choisir Akiba Rush ou Akiba Quest.");

            return View(new BoardDraftVm
            {
                ModeTag = modeTag!, MinimumPlayers = 2, MaximumPlayers = 8
            });
        }

        try
        {
            var draft = await games.GetByIdAsync(id.Value, ct);
            if (draft is null) return NotFound();
            if (draft.Game.IsArchived) return Conflict("Un jeu archivé ne peut pas être modifié.");
            if (!IsBoardMode(draft.Game.ModeTag))
                return BadRequest("Utiliser l'éditeur Arcade pour ce mode.");

            var board = GetBoard(draft);
            if (!panel) return RedirectToAction("Edit","BoardGameplayCatalog",new{area="AkibaQuiz.Api",id,section="settings"});
            return PartialView("_SettingsForm",new BoardDraftVm
            {
                Id = draft.Game.Id,
                ModeTag = draft.Game.ModeTag,
                ExpectedDraftRevision = draft.Game.DraftRevision,
                Name = draft.Game.Name,
                MinimumPlayers = draft.Common.MinimumPlayers,
                MaximumPlayers = draft.Common.MaximumPlayers,
                SessionTimeLimitSeconds = draft.Common.SessionTimeLimitSeconds,
                TurnTimeLimitSeconds = board.TurnTimeLimitSeconds,
                BoardLayoutVersionId = board.BoardLayoutVersionId,
                FinishCellId = draft.Quest?.Objective.FinishCellId,
                Stages = draft.Quest?.Objective.Stages.Select(s => new QuestStageEditorVm
                {
                    Id = s.Id,
                    Kind = s.Kind switch
                    {
                        QuestStageKind.Collect => "collect",
                        QuestStageKind.Unlock => "unlock",
                        _ => throw new ApiConflictException("Type d'étape Quest inconnu.")
                    },
                    Label = s.Label
                }).ToList() ?? []
            });
        }
        catch (ApiConflictException ex)
        {
            return Conflict(ex.Message);
        }
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Admin("AkibaQuiz/Studio/SaveBoardDraft", "AkibaQuizzBoardDraftSave")]
    public async Task<IActionResult> Save([FromForm] BoardDraftVm model, CancellationToken ct, [FromForm] bool studio = false)
    {
        if (!await authorizationService.AuthorizeAsync(User, QuizPermissions.ManageQuizGames))
            return Forbid();

        if (!IsBoardMode(model.ModeTag) || model.Id is <= 0)
            return BadRequest("Mode ou identifiant invalide.");

        // Do not trust display or geometry values from the form.
        model.BoardLayoutVersionId = null;
        model.FinishCellId = null;
        model.Stages ??= [];

        if (model.Id.HasValue)
        {
            if (model.ExpectedDraftRevision is null or <= 0)
                return Conflict("Révision absente. Rechargez le formulaire.");

            try
            {
                var current = await games.GetByIdAsync(model.Id.Value, ct);
                if (current is null) return NotFound();

                if (current.Game.IsArchived || current.Game.ModeTag != model.ModeTag)
                    return Conflict("Un jeu archivé ou d'un autre mode ne peut pas être modifié.");

                if (current.Game.DraftRevision != model.ExpectedDraftRevision)
                    return Conflict("Le brouillon a changé. Rechargez le formulaire.");

                model.BoardLayoutVersionId = GetBoard(current).BoardLayoutVersionId;
                model.FinishCellId = current.Quest?.Objective.FinishCellId;
            }
            catch (ApiConflictException ex)
            {
                return Conflict(ex.Message);
            }
        }
        else if (model.ExpectedDraftRevision.HasValue)
        {
            return BadRequest("Une création ne doit pas contenir de révision.");
        }

        if (model.MinimumPlayers is null || model.MaximumPlayers is null)
            ModelState.AddModelError("", "Le nombre de joueurs est obligatoire.");

        if (!ModelState.IsValid)
            return InvalidForm(model, studio);

        try
        {
            var request = new SaveMultimodeGameRequest
            {
                Name = model.Name,
                ModeTag = model.ModeTag,
                ExpectedDraftRevision = model.ExpectedDraftRevision,
                Common = new CommonGameConfiguration
                {
                    MinimumPlayers = model.MinimumPlayers!.Value,
                    MaximumPlayers = model.MaximumPlayers!.Value,
                    SessionTimeLimitSeconds = model.SessionTimeLimitSeconds
                }
            };
            var board = new BoardConfiguration
            {
                BoardLayoutVersionId = model.BoardLayoutVersionId,
                TurnTimeLimitSeconds = model.TurnTimeLimitSeconds
            };

            if (model.ModeTag == GameModeTags.Rush)
            {
                if (model.Stages.Count != 0)
                    throw new ApiValidationException("Rush ne comporte pas d'étapes Quest.");

                request.Rush = new RushConfiguration { Board = board };
            }
            else
            {
                request.Quest = new QuestConfiguration
                {
                    Board = board,
                    Objective = new QuestObjectiveConfiguration
                    {
                        FinishCellId = model.FinishCellId,
                        Stages = model.Stages.Select(stage => new QuestStageConfiguration
                        {
                            Id = stage?.Id ?? "",
                            Label = string.IsNullOrWhiteSpace(stage?.Label) ? null : stage.Label,
                            Kind = stage?.Kind switch
                            {
                                "collect" => QuestStageKind.Collect,
                                "unlock" => QuestStageKind.Unlock,
                                _ => throw new ApiValidationException("Type d'étape Quest invalide.")
                            }
                        }).ToList()
                    }
                };
            }

            // The repository repeats the revision/mode/archive checks atomically.
            var result = await games.SaveAsync(model.Id, request,
                User.Identity?.Name ?? User.FindFirstValue(ClaimTypes.NameIdentifier)
                    ?? "UnknownAuthenticatedUser", ct);
            if(studio) return new JsonResult(new { id = result.Game.Id, revision = result.Game.DraftRevision });
            return RedirectToAction("Edit","BoardGameplayCatalog",new { area = "AkibaQuiz.Api", id = result.Game.Id });
        }
        catch (ApiValidationException ex)
        {
            ModelState.AddModelError("", ex.Message);
            return InvalidForm(model, studio);
        }
        catch (ApiConflictException ex)
        {
            return Conflict(ex.Message);
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode == 19)
        {
            return Conflict("Contrainte SQLite : une référence ou une configuration n'est plus valide.");
        }
    }

    private IActionResult InvalidForm(BoardDraftVm model,bool studio)
    {
        if(studio)return BadRequest(new{error=string.Join(" ",ModelState.Values.SelectMany(v=>v.Errors).Select(e=>string.IsNullOrWhiteSpace(e.ErrorMessage)?"Valeur invalide.":e.ErrorMessage))});
        var result = View("Edit", model);
        result.StatusCode = 400;
        return result;
    }

    private static BoardConfiguration GetBoard(GameDraft draft)
        => draft.Game.ModeTag switch
        {
            GameModeTags.Rush when draft.Rush?.Board is not null => draft.Rush.Board,
            GameModeTags.Quest when draft.Quest?.Board is not null => draft.Quest.Board,
            _ => throw new ApiConflictException("Configuration de plateau absente.")
        };
}
