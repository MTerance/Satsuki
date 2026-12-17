using System.Reflection;
using System.Text.Json;
using AkibaQuiz.Api.Controllers;
using AkibaQuiz.Api.Mapping;
using AkibaQuiz.Application.Auditing;
using AkibaQuiz.Application.Interfaces;
using AkibaQuiz.Application.Services;
using AkibaQuiz.Contracts;
using AkibaQuiz.Contracts.Dtos.Games;
using AkibaQuiz.Contracts.Models;
using AkibaQuiz.Contracts.Models.Games;
using AkibaQuiz.Contracts.Requests;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace AkibaQuiz.Web.Tests.Api;

public sealed class MultimodeGamesApiTests
{
    private static readonly JsonSerializerOptions WireOptions = new(JsonSerializerDefaults.Web);

    private sealed class ActorProvider : IAuditActorProvider
    {
        public AuditActor GetCurrent() => new("AdminApi", "api-test-actor", null);
    }

    // Real controller, mapper, and application validator; database behavior is
    // separately qualified by the MVP-B infrastructure integration tests.
    private sealed class DraftRepository : IMultimodeGameRepository
    {
        private readonly Dictionary<long, GameDraft> drafts = new();
        private long nextId = 1;
        public int Writes { get; private set; }
        public string? LastActor { get; private set; }

        public Task<IReadOnlyList<GameDefinition>> GetAllAsync(bool includeArchived, CancellationToken ct)
            => Task.FromResult<IReadOnlyList<GameDefinition>>(
                drafts.Values.Select(d => d.Game).Where(g => includeArchived || !g.IsArchived).ToList());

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
                    throw new ApiConflictException("Conflit de brouillon.");
            }
            var key = id ?? nextId++;
            var modeId = request.ModeTag switch
            {
                GameModeTags.Arcade => 1L, GameModeTags.Rush => 2L, GameModeTags.Quest => 3L,
                _ => throw new ApiValidationException("Mode inconnu.")
            };
            var draft = new GameDraft
            {
                Game = new GameDefinition(key, request.Name, before?.Game.Author ?? author,
                    "2026-01-01", modeId, request.ModeTag, (before?.Game.DraftRevision ?? 0) + 1, false),
                Common = request.Common,
                ConfigurationSchemaVersion = 1,
                LegacyCompatible = request.ModeTag == GameModeTags.Arcade &&
                    request.Common.MinimumPlayers == 2 && request.Common.MaximumPlayers == 8 &&
                    request.Common.SessionTimeLimitSeconds is null,
                Rush = request.Rush,
                Quest = request.Quest,
                Arcade = request.Arcade is null ? null : new ArcadeConfiguration
                {
                    Rounds = request.Arcade.Rounds.Select((r, ri) => new GameRoundModel
                    {
                        Id = ri + 100, IdGame = key, Position = checked((int)r.Position),
                        Questions = r.Questions.Select((q, qi) => new RoundQuestionModel
                        {
                            Id = (ri + 1) * 1000 + qi, IdGameRound = ri + 100,
                            Position = q.Position, IdQuestionAnswer = q.IdQuestionAnswer,
                            IdQCMQuestion = q.IdQCMQuestion,
                            IdListQuestionsAnswers = q.IdListQuestionsAnswers
                        }).ToList()
                    }).ToList()
                }
            };
            drafts[key] = draft;
            LastActor = author;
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

    private static (MultimodeGamesController Controller, DraftRepository Repository) CreateController()
    {
        var repo = new DraftRepository();
        return (new MultimodeGamesController(new MultimodeGameService(repo), new ActorProvider()), repo);
    }

    private static SaveGameDraftDto Valid(string mode)
    {
        var common = new CommonConfigurationWriteDto();
        var dto = new SaveGameDraftDto { Name = "Test draft", ModeTag = mode, Common = common };
        switch (mode)
        {
            case GameModeTags.Arcade:
                dto.Arcade = new ArcadeConfigurationWriteDto
                {
                    Rounds = [new ArcadeRoundWriteDto
                    {
                        Position = 1, Questions = [new ArcadeRoundQuestionWriteDto { Position = 1, IdQuestionAnswer = 8 }]
                    }]
                };
                break;
            case GameModeTags.Rush:
                dto.Rush = new RushConfigurationWriteDto
                {
                    Board = new BoardConfigurationWriteDto { TurnTimeLimitSeconds = 45 },
                    Objective = new RushObjectiveWriteDto()
                };
                break;
            case GameModeTags.Quest:
                dto.Quest = new QuestConfigurationWriteDto
                {
                    Board = new BoardConfigurationWriteDto(),
                    Objective = new QuestObjectiveWriteDto
                    {
                        FinishCellId = "finish",
                        Stages = [new QuestStageWriteDto { Id = "collect-a", Kind = "collect" },
                                  new QuestStageWriteDto { Id = "unlock-a", Kind = "unlock" }]
                    }
                };
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(mode));
        }
        return dto;
    }

    private static GameDraftDto Created(IActionResult action)
    {
        var result = Assert.IsType<CreatedAtActionResult>(action);
        Assert.Equal(nameof(MultimodeGamesController.Get), result.ActionName);
        var dto = Assert.IsType<GameDraftDto>(result.Value);
        Assert.Equal(dto.Game.Id, Assert.IsType<long>(result.RouteValues!["id"]));
        return dto;
    }

    [Theory]
    [InlineData(GameModeTags.Arcade)]
    [InlineData(GameModeTags.Rush)]
    [InlineData(GameModeTags.Quest)]
    public async Task CreateReturns201AndCorrectModeContract(string mode)
    {
        var (controller, repository) = CreateController();
        var dto = Created(await controller.Create(Valid(mode), default));
        Assert.Equal(mode, dto.Game.ModeTag);
        Assert.Equal(1L, dto.Game.DraftRevision);
        Assert.Equal("api-test-actor", dto.Game.Author);
        Assert.Equal("api-test-actor", repository.LastActor);
        Assert.Equal(1, repository.Writes);
        Assert.Equal(mode == GameModeTags.Arcade, dto.Arcade is not null);
        Assert.Equal(mode == GameModeTags.Rush, dto.Rush is not null);
        Assert.Equal(mode == GameModeTags.Quest, dto.Quest is not null);

        if (dto.Rush is not null)
            Assert.Equal(RushObjectiveConfiguration.Rule, dto.Rush.Objective.Rule);
        if (dto.Quest is not null)
            Assert.Equal(new[] { "collect", "unlock" }, dto.Quest.Objective.Stages.Select(s => s.Kind).ToArray());

        var read = Assert.IsType<GameDraftDto>(Assert.IsType<OkObjectResult>(
            await controller.Get(dto.Game.Id, default)).Value);
        Assert.Equal(dto.Game, read.Game);
    }

    [Fact]
    public async Task UpdateReturnsNewRevisionAndRejectsStaleRevision()
    {
        var (controller, repo) = CreateController();
        var dto = Created(await controller.Create(Valid(GameModeTags.Rush), default));
        var input = Valid(GameModeTags.Rush);
        input.ExpectedDraftRevision = dto.Game.DraftRevision;
        input.Name = "Edited";
        var edited = Assert.IsType<GameDraftDto>(Assert.IsType<OkObjectResult>(
            await controller.Update(dto.Game.Id, input, default)).Value);
        Assert.Equal(2L, edited.Game.DraftRevision);
        Assert.Equal("Edited", edited.Game.Name);
        await Assert.ThrowsAsync<ApiConflictException>(() => controller.Update(dto.Game.Id, input, default));
        Assert.Equal(2, repo.Writes);
    }

    [Fact]
    public async Task CatalogueAndNotFoundAndArchivedBehavior()
    {
        var (controller, repo) = CreateController();
        var first = Created(await controller.Create(Valid(GameModeTags.Arcade), default));
        var second = Created(await controller.Create(Valid(GameModeTags.Quest), default));
        repo.Archive(second.Game.Id);
        var list = Assert.IsAssignableFrom<IReadOnlyList<GameDefinitionDto>>(
            Assert.IsType<OkObjectResult>(await controller.All(false)).Value);
        Assert.Equal(first.Game.Id, Assert.Single(list).Id);
        var all = Assert.IsAssignableFrom<IReadOnlyList<GameDefinitionDto>>(
            Assert.IsType<OkObjectResult>(await controller.All(true)).Value);
        Assert.Equal(2, all.Count);
        Assert.Contains(all, d => d.IsArchived);
        Assert.IsType<BadRequestObjectResult>(await controller.Get(0, default));
        Assert.IsType<NotFoundResult>(await controller.Get(999, default));
        var update = Valid(GameModeTags.Quest);
        update.ExpectedDraftRevision = 1;
        Assert.IsType<BadRequestObjectResult>(await controller.Update(0, update, default));
        Assert.IsType<NotFoundResult>(await controller.Update(999, update, default));
        await Assert.ThrowsAsync<ApiConflictException>(() => controller.Update(second.Game.Id, update, default));
    }

    [Fact]
    public async Task InvalidRequestsNeverReachRepositoryWrites()
    {
        var (controller, repo) = CreateController();
        var noCommon = Valid(GameModeTags.Rush); noCommon.Common = null;
        var both = Valid(GameModeTags.Arcade); both.Rush = Valid(GameModeTags.Rush).Rush;
        var invalidKind = Valid(GameModeTags.Quest); invalidKind.Quest!.Objective!.Stages![0]!.Kind = "other";
        var badQuestion = Valid(GameModeTags.Arcade); badQuestion.Arcade!.Rounds![0]!.Questions![0] = null;
        var invalidPlayers = Valid(GameModeTags.Rush); invalidPlayers.Common!.MaximumPlayers = 9;
        var invalidRevision = Valid(GameModeTags.Quest); invalidRevision.ExpectedDraftRevision = 1;
        var missingObjective = Valid(GameModeTags.Rush); missingObjective.Rush!.Objective = null;
        foreach (var bad in new[] { noCommon, both, invalidKind, badQuestion, invalidPlayers, invalidRevision, missingObjective })
            await Assert.ThrowsAsync<ApiValidationException>(() => controller.Create(bad, default));
        Assert.Equal(0, repo.Writes);
    }

    [Theory]
    [InlineData("{\"author\":\"spoof\"}")]
    [InlineData("{\"draftRevision\":1}")]
    [InlineData("{\"isArchived\":true}")]
    [InlineData("{\"legacyCompatible\":true}")]
    [InlineData("{\"common\":{\"unexpectedRule\":true}}")]
    [InlineData("{\"rush\":{\"objective\":{\"rule\":\"other\"}}}")]
    public void StrictWriteContractRejectsUnexpectedFields(string json)
        => Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<SaveGameDraftDto>(json, WireOptions));

    [Fact]
    public void QuestWireKindsAndReferencesRoundTrip()
    {
        const string json = """
            {
              "name":"Quest",
              "modeTag":"AKIBA_QUEST",
              "common":{"minimumPlayers":2,"maximumPlayers":8,"sessionTimeLimitSeconds":600},
              "quest":{
                "board":{"boardLayoutVersionId":12,"turnTimeLimitSeconds":45},
                "objective":{"finishCellId":"finish","stages":[{"id":"a","kind":"collect"},{"id":"b","kind":"unlock"}]}
              }
            }
            """;
        var input = JsonSerializer.Deserialize<SaveGameDraftDto>(json, WireOptions);
        var request = MultimodeGameApiMapper.ToRequest(input);
        Assert.Equal(12L, request.Quest!.Board.BoardLayoutVersionId!.Value);
        Assert.Equal(600, request.Common.SessionTimeLimitSeconds!.Value);
        Assert.Equal(QuestStageKind.Collect, request.Quest.Objective.Stages[0].Kind);
        Assert.Equal(QuestStageKind.Unlock, request.Quest.Objective.Stages[1].Kind);
        Assert.Null(request.Arcade);
        Assert.Null(request.Rush);
    }

    [Fact]
    public void ControllerUsesExistingAdminKeyAndExceptionFiltersAndNoStore()
    {
        var type = typeof(MultimodeGamesController);
        var filters = type.GetCustomAttributes<TypeFilterAttribute>().Select(f => f.ImplementationType.Name).ToArray();
        Assert.Contains("AdminApiKeyFilter", filters);
        Assert.Contains("ApiExceptionFilter", filters);
        Assert.DoesNotContain("CielCatalogApiKeyFilter", filters);
        Assert.Equal("api/v2/admin/games", type.GetCustomAttribute<RouteAttribute>()!.Template);
        Assert.True(type.GetCustomAttribute<ResponseCacheAttribute>()!.NoStore);
        Assert.NotNull(type.GetCustomAttribute<ApiControllerAttribute>());
        Assert.Equal("{id:long}/draft", type.GetMethod(nameof(MultimodeGamesController.Update))!
            .GetCustomAttribute<HttpPutAttribute>()!.Template);
    }
}
