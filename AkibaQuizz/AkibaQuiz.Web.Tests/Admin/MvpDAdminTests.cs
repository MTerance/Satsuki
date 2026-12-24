using System.Security.Claims;
using System.Text.Json;
using AkibaQuiz.Api.Admin;
using AkibaQuiz.Api.Admin.GameCatalog;
using AkibaQuiz.Api.Controllers;
using AkibaQuiz.Application.Interfaces;
using AkibaQuiz.Application.Services;
using AkibaQuiz.Contracts;
using AkibaQuiz.Contracts.Models;
using AkibaQuiz.Contracts.Models.Games;
using AkibaQuiz.Contracts.Requests;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Xunit;

namespace AkibaQuiz.Web.Tests.Admin;

public sealed class MvpDAdminTests
{
    private static readonly CancellationToken Ct = CancellationToken.None;

    private sealed class PermissionStub(params bool[] answers) : IAuthorizationService
    {
        private readonly Queue<bool> results = new(answers);
        private Task<AuthorizationResult> Next() => Task.FromResult(
            results.Count > 0 && results.Dequeue() ? AuthorizationResult.Success() : AuthorizationResult.Failed());
        public Task<AuthorizationResult> AuthorizeAsync(ClaimsPrincipal user, object? resource,
            IEnumerable<IAuthorizationRequirement> requirements) => Next();
        public Task<AuthorizationResult> AuthorizeAsync(ClaimsPrincipal user, object? resource, string policyName) => Next();
    }

    private sealed class UrlStub : IUrlHelper
    {
        public ActionContext ActionContext { get; } = new();
        public string? Action(UrlActionContext actionContext) => "/admin/test-editor";
        public string? Content(string? contentPath) => contentPath;
        public bool IsLocalUrl(string? url) => url?.StartsWith("/") == true;
        public string? Link(string? routeName, object? values) => "/admin/test-editor";
        public string? RouteUrl(UrlRouteContext routeContext) => "/admin/test-editor";
    }

    private sealed class Repository : IMultimodeGameRepository
    {
        private readonly Dictionary<long, GameDraft> drafts = [];
        private long nextId = 1;
        public int Writes { get; private set; }
        public string? LastActor { get; private set; }
        public SaveMultimodeGameRequest? LastRequest { get; private set; }
        public Task<IReadOnlyList<GameDefinition>> GetAllAsync(bool includeArchived, CancellationToken ct)
            => Task.FromResult<IReadOnlyList<GameDefinition>>(drafts.Values.Select(d => d.Game)
                .Where(g => includeArchived || !g.IsArchived).ToList());
        public Task<GameDraft?> GetByIdAsync(long id, CancellationToken ct)
            => Task.FromResult(drafts.GetValueOrDefault(id));
        public Task<GameDraft> SaveAsync(long? id, SaveMultimodeGameRequest request, string author, CancellationToken ct)
        {
            GameDraft? before = null;
            if (id.HasValue)
            {
                if (!drafts.TryGetValue(id.Value, out before)) throw new KeyNotFoundException();
                if (before.Game.IsArchived || before.Game.ModeTag != request.ModeTag ||
                    before.Game.DraftRevision != request.ExpectedDraftRevision)
                    throw new ApiConflictException("Conflit de révision, mode ou archive.");
            }
            var key = id ?? nextId++;
            var modeId = request.ModeTag switch
            {
                GameModeTags.Arcade => 1L, GameModeTags.Rush => 2L, GameModeTags.Quest => 3L,
                _ => throw new ApiValidationException("Mode invalide.")
            };
            var draft = new GameDraft
            {
                Game = new GameDefinition(key, request.Name, before?.Game.Author ?? author,
                    null, modeId, request.ModeTag, (before?.Game.DraftRevision ?? 0) + 1, false),
                Common = request.Common,
                LegacyCompatible = request.ModeTag == GameModeTags.Arcade &&
                    request.Common.MinimumPlayers == 2 && request.Common.MaximumPlayers == 8 &&
                    request.Common.SessionTimeLimitSeconds is null,
                ConfigurationSchemaVersion = 1,
                Rush = request.Rush,
                Quest = request.Quest,
                Arcade = request.Arcade is null ? null : new ArcadeConfiguration
                {
                    Rounds = request.Arcade.Rounds.Select((r, i) => new GameRoundModel
                    {
                        Id = i + 1, IdGame = key, Position = checked((int)r.Position),
                        Questions = r.Questions.Select((q, j) => new RoundQuestionModel
                        {
                            Id = (i + 1) * 1000L + j, IdGameRound = i + 1, Position = q.Position,
                            IdQuestionAnswer = q.IdQuestionAnswer, IdQCMQuestion = q.IdQCMQuestion,
                            IdListQuestionsAnswers = q.IdListQuestionsAnswers
                        }).ToList()
                    }).ToList()
                }
            };
            drafts[key] = draft;
            LastActor = author;
            LastRequest = request;
            Writes++;
            return Task.FromResult(draft);
        }

        public void Archive(long id)
        {
            var d = drafts[id];
            drafts[id] = new GameDraft
            {
                Game = d.Game with { IsArchived = true },
                Common = d.Common, Arcade = d.Arcade, Rush = d.Rush, Quest = d.Quest,
                ConfigurationSchemaVersion = d.ConfigurationSchemaVersion, LegacyCompatible = d.LegacyCompatible
            };
        }
    }

    private static T AttachUser<T>(T controller) where T : Controller
    {
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(
                    [new Claim(ClaimTypes.Name, "orchard-test")], "Tests"))
            }
        };
        controller.Url = new UrlStub();
        return controller;
    }

    private static SaveMultimodeGameRequest Seed(string mode) => new()
    {
        Name = "Jeu de test",
        ModeTag = mode,
        Common = new CommonGameConfiguration(),
        Arcade = mode == GameModeTags.Arcade ? new SaveArcadeConfiguration
        {
            Rounds = [new SaveGameRoundRequest { Position = 1,
                Questions = [new SaveRoundQuestionRequest { Position = 1, IdQuestionAnswer = 8 }] }]
        } : null,
        Rush = mode == GameModeTags.Rush ? new RushConfiguration
        {
            Board = new BoardConfiguration { BoardLayoutVersionId = 21 }
        } : null,
        Quest = mode == GameModeTags.Quest ? new QuestConfiguration
        {
            Board = new BoardConfiguration { BoardLayoutVersionId = 21 },
            Objective = new QuestObjectiveConfiguration
            {
                FinishCellId = "finish-21",
                Stages = [new QuestStageConfiguration { Id = "stage-a", Kind = QuestStageKind.Collect }]
            }
        } : null
    };

    private static BoardDraftVm Form(string mode, long? id = null, long? revision = null)
        => new()
        {
            ModeTag = mode, Id = id, ExpectedDraftRevision = revision,
            Name = "Nouveau brouillon", MinimumPlayers = 3, MaximumPlayers = 6,
            SessionTimeLimitSeconds = 600, TurnTimeLimitSeconds = 30,
            Stages = mode == GameModeTags.Quest
                ? [new QuestStageEditorVm { Id = "stage-a", Kind = "unlock", Label = "Porte" }]
                : []
        };

    private static QuizStudioController ArcadeController(IMultimodeGameService service, bool allow)
        => AttachUser(new QuizStudioController(null!, null!, service, null!, null!, null!,
            null!, new PermissionStub(allow), null!));

    private static GameSaveFormVm ArcadeForm(long? id = null, string? revision = null)
        => new()
        {
            Id = id, Revision = revision, MinimumPlayers = 3, MaximumPlayers = 6,
            SessionTimeLimitSeconds = 900,
            Payload = JsonSerializer.Serialize(new SaveGameRequest
            {
                Name = "Arcade test", Rounds = Seed(GameModeTags.Arcade).Arcade!.Rounds
            })
        };

    [Theory]
    [InlineData(GameModeTags.Arcade, "QuizStudio", "GameEditor")]
    [InlineData(GameModeTags.Rush, "BoardGameplayCatalog", "Edit")]
    [InlineData(GameModeTags.Quest, "BoardGameplayCatalog", "Edit")]
    public async Task Legacy_publication_review_redirects_to_current_studio(string mode, string controllerName, string actionName)
    {
        var repo = new Repository();
        var draft = await repo.SaveAsync(null, Seed(mode), "orchard-test", Ct);
        var controller = AttachUser(new GamePublicationCatalogController(null!,
            new MultimodeGameService(repo), new PermissionStub(true, true)));
        var result = Assert.IsType<RedirectToActionResult>(await controller.Review(draft.Game.Id, Ct));
        Assert.Equal(controllerName, result.ControllerName);
        Assert.Equal(actionName, result.ActionName);
        Assert.Equal("controls", result.RouteValues!["section"]);
        Assert.Equal(draft.Game.Id, result.RouteValues["id"]);
    }

    [Fact]
    public async Task Legacy_publication_review_preserves_permission_checks()
    {
        var repo = new Repository();
        var draft = await repo.SaveAsync(null, Seed(GameModeTags.Arcade), "orchard-test", Ct);
        var controller = AttachUser(new GamePublicationCatalogController(null!,
            new MultimodeGameService(repo), new PermissionStub(true, false)));
        Assert.IsType<ForbidResult>(await controller.Review(draft.Game.Id, Ct));
    }

    [Fact]
    public async Task Catalogue_requires_view_permission()
    {
        var controller = AttachUser(new GameCatalogController(new MultimodeGameService(new Repository()),
            new PermissionStub(false)));
        Assert.IsType<ForbidResult>(await controller.Index(null, null, Ct));
    }

    [Fact]
    public async Task Catalogue_default_includes_all_active_modes_but_not_archived()
    {
        var repo = new Repository();
        var service = new MultimodeGameService(repo);
        foreach (var mode in new[] { GameModeTags.Arcade, GameModeTags.Rush, GameModeTags.Quest })
            await service.SaveAsync(null, Seed(mode), "seed", Ct);
        var archived = await service.SaveAsync(null, Seed(GameModeTags.Rush), "seed", Ct);
        repo.Archive(archived.Game.Id);
        var controller = AttachUser(new GameCatalogController(service, new PermissionStub(true, false)));
        var model = Assert.IsType<GameCatalogIndexVm>(
            Assert.IsType<ViewResult>(await controller.Index(null, null, Ct)).ViewData!.Model);
        Assert.Equal(3, model.Games.Count);
        Assert.Equal(3, model.Games.Select(g => g.ModeTag).Distinct().Count());
        Assert.False(model.CanManageGames);
        Assert.All(model.Games, g => Assert.False(g.IsArchived));
    }

    [Fact]
    public async Task Catalogue_filters_mode_and_archived_state()
    {
        var repo = new Repository();
        var service = new MultimodeGameService(repo);
        var quest = await service.SaveAsync(null, Seed(GameModeTags.Quest), "seed", Ct);
        await service.SaveAsync(null, Seed(GameModeTags.Quest), "seed", Ct);
        var rush = await service.SaveAsync(null, Seed(GameModeTags.Rush), "seed", Ct);
        repo.Archive(quest.Game.Id);
        repo.Archive(rush.Game.Id);
        var controller = AttachUser(new GameCatalogController(service, new PermissionStub(true, true)));
        var model = Assert.IsType<GameCatalogIndexVm>(Assert.IsType<ViewResult>(
            await controller.Index(GameModeTags.Quest, "archived", Ct)).ViewData!.Model);
        Assert.Equal(quest.Game.Id, Assert.Single(model.Games).Id);
        Assert.True(model.CanManageGames);
    }

    [Fact]
    public async Task Catalogue_rejects_unknown_filter()
    {
        var controller = AttachUser(new GameCatalogController(new MultimodeGameService(new Repository()),
            new PermissionStub(true)));
        Assert.IsType<BadRequestObjectResult>(await controller.Index("bad", "active", Ct));
    }

    [Theory]
    [InlineData(GameModeTags.Rush)]
    [InlineData(GameModeTags.Quest)]
    public async Task Board_create_uses_same_draft_service_and_actor(string mode)
    {
        var repo = new Repository();
        var controller = AttachUser(new BoardDraftController(new MultimodeGameService(repo), new PermissionStub(true)));
        var action = Assert.IsType<RedirectToActionResult>(await controller.Save(Form(mode), Ct));
        Assert.Equal("Edit", action.ActionName);
        Assert.Equal(1, repo.Writes);
        Assert.Equal(mode, repo.LastRequest!.ModeTag);
        Assert.Equal(3, repo.LastRequest.Common.MinimumPlayers);
        Assert.Equal("orchard-test", repo.LastActor);
        Assert.Equal(1, (await repo.GetByIdAsync(1, Ct))!.Game.DraftRevision);
        if (mode == GameModeTags.Quest)
            Assert.Equal(QuestStageKind.Unlock, Assert.Single(repo.LastRequest.Quest!.Objective.Stages).Kind);
        else
            Assert.NotNull(repo.LastRequest.Rush);
    }

    [Fact]
    public async Task Board_edit_requires_manage_permission()
    {
        var repo = new Repository();
        var controller = AttachUser(new BoardDraftController(new MultimodeGameService(repo), new PermissionStub(false, false)));
        Assert.IsType<ForbidResult>(await controller.Edit(null, GameModeTags.Rush, Ct));
        Assert.IsType<ForbidResult>(await controller.Save(Form(GameModeTags.Rush), Ct));
        Assert.Equal(0, repo.Writes);
    }

    [Fact]
    public async Task Quest_update_preserves_geometry_and_increments_revision()
    {
        var repo = new Repository();
        var service = new MultimodeGameService(repo);
        var first = await service.SaveAsync(null, Seed(GameModeTags.Quest), "seed", Ct);
        // The studio redirect, settings partial and save each authorize independently.
        var controller = AttachUser(new BoardDraftController(service, new PermissionStub(true, true, true)));
        Assert.IsType<RedirectToActionResult>(await controller.Edit(first.Game.Id, null, Ct));
        var view = Assert.IsType<PartialViewResult>(await controller.Edit(first.Game.Id, null, Ct, panel:true));
        var input = Assert.IsType<BoardDraftVm>(view.ViewData!.Model);
        Assert.Equal("collect", Assert.Single(input.Stages).Kind);
        var form = Form(GameModeTags.Quest, first.Game.Id, first.Game.DraftRevision);
        form.BoardLayoutVersionId = 999;
        form.FinishCellId = "tampered";
        form.Stages.Add(new QuestStageEditorVm { Id = "stage-b", Kind = "collect" });
        Assert.IsType<RedirectToActionResult>(await controller.Save(form, Ct));
        var after = (await service.GetByIdAsync(first.Game.Id, Ct))!;
        Assert.Equal(2, after.Game.DraftRevision);
        Assert.Equal(21L, after.Quest!.Board.BoardLayoutVersionId);
        Assert.Equal("finish-21", after.Quest.Objective.FinishCellId);
        Assert.Equal(new[] { "stage-a", "stage-b" }, after.Quest.Objective.Stages.Select(s => s.Id));
    }

    [Fact]
    public async Task Board_stale_revision_and_mode_switch_are_rejected()
    {
        var repo = new Repository();
        var service = new MultimodeGameService(repo);
        var draft = await service.SaveAsync(null, Seed(GameModeTags.Rush), "seed", Ct);
        var controller = AttachUser(new BoardDraftController(service, new PermissionStub(true, true)));
        Assert.IsType<ConflictObjectResult>(await controller.Save(Form(GameModeTags.Rush, draft.Game.Id, 999), Ct));
        Assert.IsType<ConflictObjectResult>(await controller.Save(Form(GameModeTags.Quest, draft.Game.Id, 1), Ct));
        Assert.Equal(1, repo.Writes);
    }

    [Fact]
    public async Task Archived_board_is_not_editable()
    {
        var repo = new Repository();
        var service = new MultimodeGameService(repo);
        var draft = await service.SaveAsync(null, Seed(GameModeTags.Rush), "seed", Ct);
        repo.Archive(draft.Game.Id);
        var controller = AttachUser(new BoardDraftController(service, new PermissionStub(true, true)));
        Assert.IsType<ConflictObjectResult>(await controller.Edit(draft.Game.Id, null, Ct));
        Assert.IsType<ConflictObjectResult>(await controller.Save(Form(GameModeTags.Rush, draft.Game.Id, 1), Ct));
        Assert.Equal(1, repo.Writes);
    }

    [Fact]
    public async Task Invalid_board_settings_return_form_without_write()
    {
        var repo = new Repository();
        var controller = AttachUser(new BoardDraftController(new MultimodeGameService(repo), new PermissionStub(true)));
        var form = Form(GameModeTags.Quest);
        form.Stages.Add(new QuestStageEditorVm { Id = "stage-a", Kind = "collect" });
        var result = Assert.IsType<ViewResult>(await controller.Save(form, Ct));
        Assert.Equal(400, result.StatusCode);
        Assert.False(controller.ModelState.IsValid);
        Assert.Equal(0, repo.Writes);
    }

    [Fact]
    public async Task Arcade_save_creates_and_updates_multimode_configuration()
    {
        var repo = new Repository();
        var service = new MultimodeGameService(repo);
        var create = ArcadeController(service, true);
        Assert.IsType<OkObjectResult>(await create.SaveGame(ArcadeForm(), Ct));
        var current = (await service.GetByIdAsync(1, Ct))!;
        Assert.False(current.LegacyCompatible);
        Assert.Equal(1, current.Game.DraftRevision);
        Assert.Equal(900, current.Common.SessionTimeLimitSeconds);
        var edit = ArcadeController(service, true);
        var form = ArcadeForm(1, "1");
        form.MinimumPlayers = 2;
        form.MaximumPlayers = 8;
        form.SessionTimeLimitSeconds = null;
        Assert.IsType<OkObjectResult>(await edit.SaveGame(form, Ct));
        var after = (await service.GetByIdAsync(1, Ct))!;
        Assert.Equal(2, after.Game.DraftRevision);
        Assert.True(after.LegacyCompatible);
        Assert.Equal(8L, Assert.Single(Assert.Single(after.Arcade!.Rounds).Questions).IdQuestionAnswer);
    }

    [Fact]
    public async Task Arcade_rejects_stale_revision_and_old_hash()
    {
        var repo = new Repository();
        var service = new MultimodeGameService(repo);
        await service.SaveAsync(null, Seed(GameModeTags.Arcade), "seed", Ct);
        Assert.IsType<ConflictObjectResult>(await ArcadeController(service, true)
            .SaveGame(ArcadeForm(1, "999"), Ct));
        Assert.IsType<ConflictObjectResult>(await ArcadeController(service, true)
            .SaveGame(ArcadeForm(1, "old-hash"), Ct));
        Assert.Equal(1, repo.Writes);
    }

    [Fact]
    public async Task Arcade_does_not_change_board_mode()
    {
        var repo = new Repository();
        var service = new MultimodeGameService(repo);
        await service.SaveAsync(null, Seed(GameModeTags.Rush), "seed", Ct);
        Assert.IsType<ConflictObjectResult>(await ArcadeController(service, true)
            .SaveGame(ArcadeForm(1, "1"), Ct));
        Assert.Equal(1, repo.Writes);
    }

    [Fact]
    public async Task Arcade_missing_common_or_manage_permission_does_not_write()
    {
        var repo = new Repository();
        var service = new MultimodeGameService(repo);
        var form = ArcadeForm();
        form.MinimumPlayers = null;
        Assert.IsType<BadRequestObjectResult>(await ArcadeController(service, true).SaveGame(form, Ct));
        Assert.IsType<ForbidResult>(await ArcadeController(service, false).SaveGame(ArcadeForm(), Ct));
        Assert.Equal(0, repo.Writes);
    }

    [Fact]
    public void Write_actions_require_antiforgery()
    {
        Assert.NotEmpty(typeof(BoardDraftController).GetMethod(nameof(BoardDraftController.Save))!
            .GetCustomAttributes(typeof(ValidateAntiForgeryTokenAttribute), false));
        Assert.NotEmpty(typeof(QuizStudioController).GetMethod(nameof(QuizStudioController.SaveGame))!
            .GetCustomAttributes(typeof(ValidateAntiForgeryTokenAttribute), false));
    }
}
