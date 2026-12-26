using AkibaQuiz.Application.Auditing;
using AkibaQuiz.Application.Interfaces;
using AkibaQuiz.Application.Services;
using AkibaQuiz.Contracts;
using AkibaQuiz.Contracts.Models;
using AkibaQuiz.Contracts.Models.Games;
using AkibaQuiz.Contracts.Requests;
using AkibaQuiz.Infrastructure.Auditing;
using AkibaQuiz.Infrastructure.Database;
using AkibaQuiz.Infrastructure.Repositories;
using Dapper;
using Microsoft.Data.Sqlite;
using Xunit;

namespace AkibaQuiz.Infrastructure.Tests.Games;

public sealed class MultimodeDraftTests
{
    private sealed class ActorProvider : IAuditActorProvider
    {
        public AuditActor GetCurrent() => new("System", "mvp-b-tests", null);
    }

    private static async Task MigrateAsync(SqliteConnection db)
    {
        await db.ExecuteAsync(GameModesMigrationTests.LegacySchema);
        await db.ExecuteAsync(GameModesMigrationTests.MigrationSql());
        await db.ExecuteAsync("UPDATE Games SET DraftRevision=7 WHERE Id=10;");
        await db.ExecuteAsync(GameModesMigrationTests.MigrationSql("002_MvpB_GameDraftConfigurations.sql"));
    }

    private sealed class Fixture : IAsyncDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"akiba-mvp-b-{Guid.NewGuid():N}.db");
        public MultimodeGameService Service { get; private set; } = null!;
        public GameRepository Legacy { get; private set; } = null!;

        public SqliteConnection Open() => new(new SqliteConnectionStringBuilder
        {
            DataSource = Path, ForeignKeys = true, Pooling = false
        }.ToString());

        public async Task InitializeAsync()
        {
            await using var db = Open();
            await db.OpenAsync();
            await MigrateAsync(db);
            var factory = new SqliteConnectionFactory(Path);
            var audit = new AuditTrail(new ActorProvider());
            Service = new MultimodeGameService(new MultimodeGameRepository(factory, audit));
            Legacy = new GameRepository(factory, audit);
        }

        public ValueTask DisposeAsync()
        {
            SqliteConnection.ClearAllPools();
            if (File.Exists(Path)) File.Delete(Path);
            return ValueTask.CompletedTask;
        }
    }

    private static SaveMultimodeGameRequest Arcade(string name = "Arcade modern") => new()
    {
        Name = name, ModeTag = GameModeTags.Arcade,
        Arcade = new SaveArcadeConfiguration { Rounds = [new SaveGameRoundRequest
        {
            Position = 1, Questions = [new SaveRoundQuestionRequest { Position = 1, IdQuestionAnswer = 8 }]
        }] }
    };

    private static SaveMultimodeGameRequest Rush() => new()
    {
        Name = "Rush draft", ModeTag = GameModeTags.Rush,
        Common = new CommonGameConfiguration { SessionTimeLimitSeconds = 600 },
        Rush = new RushConfiguration { Board = new BoardConfiguration { TurnTimeLimitSeconds = 45 } }
    };

    private static SaveMultimodeGameRequest Quest() => new()
    {
        Name = "Quest draft", ModeTag = GameModeTags.Quest,
        Quest = new QuestConfiguration
        {
            Objective = new QuestObjectiveConfiguration
            {
                FinishCellId = "finish",
                Stages = [new() { Id = "collect-1", Kind = QuestStageKind.Collect },
                          new() { Id = "unlock-1", Kind = QuestStageKind.Unlock }]
            }
        }
    };

    [Fact]
    public async Task MigrationPreservesArcadeIdentityAndRevision()
    {
        await using var f = new Fixture();
        await f.InitializeAsync();
        var legacy = await f.Service.GetByIdAsync(10, default);
        Assert.NotNull(legacy);
        Assert.Equal(7L, legacy!.Game.DraftRevision);
        Assert.True(legacy.LegacyCompatible);
        Assert.Equal(20L, Assert.Single(legacy.Arcade!.Rounds).Id);
        Assert.Equal(30L, Assert.Single(legacy.Arcade.Rounds[0].Questions).Id);
        Assert.Null(legacy.Rush);
        Assert.Null(legacy.Quest);
        Assert.Equal(2, legacy.Common.MinimumPlayers);
        Assert.Equal(8, legacy.Common.MaximumPlayers);

        // Historical creation still creates one default row and deletion cascades.
        var request = new SaveGameRequest { Name = "Legacy create", Rounds = Arcade().Arcade!.Rounds };
        var id = await f.Legacy.SaveAsync(null, request, "test", default);
        Assert.True((await f.Service.GetByIdAsync(id, default))!.LegacyCompatible);
        Assert.True(await f.Legacy.DeleteAsync(id, default));

        await using var db = f.Open();
        await db.OpenAsync();
        Assert.Equal(1L, await db.ExecuteScalarAsync<long>("SELECT count(*) FROM GameDraftConfigurations"));
        Assert.Empty(await db.QueryAsync("PRAGMA foreign_key_check"));
    }

    [Fact]
    public async Task ThreeModesRoundTripAndLegacyViewIsSafe()
    {
        await using var f = new Fixture();
        await f.InitializeAsync();
        var arcade = await f.Service.SaveAsync(null, Arcade(), "test", default);
        var rush = await f.Service.SaveAsync(null, Rush(), "test", default);
        var quest = await f.Service.SaveAsync(null, Quest(), "test", default);

        Assert.Equal(4, (await f.Service.GetAllAsync(false, default)).Count);
        Assert.True(arcade.LegacyCompatible);
        Assert.NotNull(arcade.Arcade);
        Assert.False(rush.LegacyCompatible);
        Assert.Null(rush.Rush!.Board.BoardLayoutVersionId);
        Assert.Equal(600, rush.Common.SessionTimeLimitSeconds!.Value);
        Assert.Equal(45, rush.Rush.Board.TurnTimeLimitSeconds!.Value);
        Assert.Null(rush.Arcade);
        Assert.Equal("finish", quest.Quest!.Objective.FinishCellId);
        Assert.Equal(QuestStageKind.Unlock, quest.Quest.Objective.Stages[1].Kind);
        Assert.Null(quest.Arcade);

        // New Arcade rules not represented by legacy DTOs are hidden.
        var request = Arcade("Arcade custom");
        request.Common.MaximumPlayers = 4;
        var custom = await f.Service.SaveAsync(null, request, "test", default);
        Assert.False(custom.LegacyCompatible);

        Assert.Equal(2, (await f.Legacy.GetAllAsync(default)).Count);
        foreach (var id in new[] { rush.Game.Id, quest.Game.Id, custom.Game.Id })
        {
            Assert.Null(await f.Legacy.GetByIdAsync(id, default));
            await Assert.ThrowsAsync<ApiConflictException>(() => f.Legacy.SaveAsync(id,
                new SaveGameRequest { Name = "Legacy write", Rounds = Arcade().Arcade!.Rounds }, "test", default));
            Assert.False(await f.Legacy.DeleteAsync(id, default));
        }
        await using var db = f.Open();
        await db.OpenAsync();
        Assert.Equal(0L, await db.ExecuteScalarAsync<long>(
            "SELECT count(*) FROM GameRounds WHERE IdGame IN (@rush,@quest)",
            new { rush = rush.Game.Id, quest = quest.Game.Id }));
        Assert.Equal(4L, await db.ExecuteScalarAsync<long>("SELECT count(*) FROM AuditEvents"));
        Assert.Empty(await db.QueryAsync("PRAGMA foreign_key_check"));
    }

    [Fact]
    public async Task OptimisticRevisionAndModeAreProtected()
    {
        await using var f = new Fixture();
        await f.InitializeAsync();
        var request = Rush();
        var saved = await f.Service.SaveAsync(null, request, "test", default);
        request.ExpectedDraftRevision = saved.Game.DraftRevision;
        request.Name = "Rush updated";
        var edited = await f.Service.SaveAsync(saved.Game.Id, request, "test", default);
        Assert.Equal(saved.Game.DraftRevision + 1, edited.Game.DraftRevision);

        request.Name = "Stale";
        await Assert.ThrowsAsync<ApiConflictException>(() => f.Service.SaveAsync(saved.Game.Id, request, "test", default));
        var wrongMode = Quest();
        wrongMode.ExpectedDraftRevision = edited.Game.DraftRevision;
        await Assert.ThrowsAsync<ApiConflictException>(() => f.Service.SaveAsync(saved.Game.Id, wrongMode, "test", default));

        var arcadeUpdate = Arcade("After historical edit");
        arcadeUpdate.ExpectedDraftRevision = 7;
        await f.Legacy.SaveAsync(10, new SaveGameRequest { Name="Legacy edited", Rounds=arcadeUpdate.Arcade!.Rounds }, "test", default);
        await Assert.ThrowsAsync<ApiConflictException>(() => f.Service.SaveAsync(10, arcadeUpdate, "test", default));

        var latest = await f.Service.GetByIdAsync(saved.Game.Id, default);
        Assert.Equal("Rush updated", latest!.Game.Name);
        Assert.Equal(edited.Game.DraftRevision, latest.Game.DraftRevision);
    }

    [Fact]
    public async Task InvalidDraftsRejectedWithoutWriting()
    {
        await using var f = new Fixture();
        await f.InitializeAsync();

        var both = Rush(); both.Quest = new QuestConfiguration();
        var invalidMode = Rush(); invalidMode.ModeTag = "SOMETHING";
        var badPlayers = Rush(); badPlayers.Common.MaximumPlayers = 9;
        var badBoard = Rush(); badBoard.Rush!.Board.BoardLayoutVersionId = -1;
        var badStage = Quest(); badStage.Quest!.Objective.Stages[1].Id = "collect-1";
        var badRevision = Quest(); badRevision.ExpectedDraftRevision = 1;
        var badQa = Arcade(); badQa.Arcade!.Rounds[0].Questions[0].IdQuestionAnswer = 999;
        foreach (var bad in new[] { both, invalidMode, badPlayers, badBoard, badStage, badRevision, badQa })
            await Assert.ThrowsAsync<ApiValidationException>(() => f.Service.SaveAsync(null,bad,"test",default));
        Assert.Single(await f.Service.GetAllAsync(false,default));
        await using var db = f.Open();
        await db.OpenAsync();
        Assert.Equal(0L, await db.ExecuteScalarAsync<long>("SELECT count(*) FROM AuditEvents"));
    }

    [Fact]
    public async Task AuditFailureRollsBackNewDraftAndArchiveBlocksModification()
    {
        await using var f = new Fixture();
        await f.InitializeAsync();
        await using (var db = f.Open())
        {
            await db.OpenAsync();
            await db.ExecuteAsync("""
                UPDATE Games SET IsArchived=1 WHERE Id=10;
                CREATE TRIGGER reject_audit BEFORE INSERT ON AuditEvents BEGIN
                    SELECT RAISE(ABORT,'test rejection');
                END;
                """);
        }
        var update = Arcade();
        update.ExpectedDraftRevision = 7;
        await Assert.ThrowsAsync<ApiConflictException>(() => f.Service.SaveAsync(10,update,"test",default));
        await Assert.ThrowsAsync<SqliteException>(() => f.Service.SaveAsync(null,Rush(),"test",default));
        Assert.Empty(await f.Service.GetAllAsync(false,default));
        Assert.Single(await f.Service.GetAllAsync(true,default));
        await using var verify = f.Open();
        await verify.OpenAsync();
        Assert.Equal(1L, await verify.ExecuteScalarAsync<long>("SELECT count(*) FROM GameDraftConfigurations"));
        Assert.Equal(0L, await verify.ExecuteScalarAsync<long>("SELECT count(*) FROM AuditEvents"));
    }
}
