using AkibaQuiz.Application.Auditing;
using AkibaQuiz.Application.Interfaces;
using AkibaQuiz.Contracts;
using AkibaQuiz.Contracts.Models;
using AkibaQuiz.Contracts.Requests;
using AkibaQuiz.Infrastructure.Auditing;
using AkibaQuiz.Infrastructure.Database;
using AkibaQuiz.Infrastructure.Repositories;
using Dapper;
using Microsoft.Data.Sqlite;
using Xunit;

namespace AkibaQuiz.Infrastructure.Tests.Games;

public sealed class GameModesMigrationTests
{
    private sealed class TestActorProvider : IAuditActorProvider
    {
        public AuditActor GetCurrent() => new("System", "mvp-a-tests", null);
    }

    internal static string MigrationSql(string name = "001_MvpA_GameModes.sql")
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, "database", "migrations", name);
            if (File.Exists(path)) return File.ReadAllText(path);
        }
        throw new FileNotFoundException("Migration SQL MVP-A-001 not found in the repository.");
    }

    internal const string LegacySchema = """
        PRAGMA foreign_keys=ON;
        CREATE TABLE GameModes (
            Id INTEGER PRIMARY KEY AUTOINCREMENT, Name TEXT NOT NULL, Tag TEXT NOT NULL,
            DateCreation TEXT NOT NULL, DateUpdated TEXT NOT NULL, Author TEXT NOT NULL);
        CREATE TABLE Games (
            Id INTEGER PRIMARY KEY AUTOINCREMENT, Name TEXT NOT NULL,
            Author TEXT NOT NULL, CreationDate TEXT);
        CREATE TABLE QuestionsAnswers (Id INTEGER PRIMARY KEY);
        CREATE TABLE QCMQuestion (Id INTEGER PRIMARY KEY);
        CREATE TABLE GameRounds (
            Id INTEGER PRIMARY KEY AUTOINCREMENT, Position INTEGER NOT NULL,
            IdGame INTEGER NOT NULL REFERENCES Games(Id));
        CREATE TABLE RoundQuestions (
            Id INTEGER PRIMARY KEY AUTOINCREMENT, Position INTEGER NOT NULL,
            IdGameRound INTEGER NOT NULL REFERENCES GameRounds(Id),
            IdQuestionAnswer INTEGER REFERENCES QuestionsAnswers(Id),
            IdQCMQuestion INTEGER REFERENCES QCMQuestion(Id),
            IdListQuestionsAnswers INTEGER);
        CREATE TABLE AuditEvents (
            Id INTEGER PRIMARY KEY AUTOINCREMENT, OccurredAtUtc TEXT NOT NULL,
            EntityType TEXT NOT NULL, EntityId INTEGER NOT NULL, Action TEXT NOT NULL,
            ActorType TEXT NOT NULL, ActorId TEXT NOT NULL,
            CorrelationId TEXT, DetailsJson TEXT);
        INSERT INTO QuestionsAnswers VALUES (8);
        INSERT INTO QCMQuestion VALUES (7);
        INSERT INTO Games (Id,Name,Author,CreationDate) VALUES (10,'Legacy','test','2026-01-01');
        INSERT INTO GameRounds (Id,IdGame,Position) VALUES (20,10,1);
        INSERT INTO RoundQuestions (Id,Position,IdGameRound,IdQuestionAnswer)
          VALUES (30,1,20,8);
        """;

    [Fact]
    public async Task MigrationPreservesIds_AndRejectsInvalidModeChanges()
    {
        await using var db = new SqliteConnection("Data Source=:memory:;Foreign Keys=True");
        await db.OpenAsync();
        await db.ExecuteAsync(LegacySchema);
        await db.ExecuteAsync(MigrationSql());

        Assert.Equal(3L, await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM GameModes"));
        Assert.Equal(1L, await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM SchemaMigrations"));
        Assert.Equal("ARCADE", await db.ExecuteScalarAsync<string>(
            "SELECT gm.Tag FROM Games g JOIN GameModes gm ON gm.Id=g.IdGameMode WHERE g.Id=10"));
        Assert.Equal(20L, await db.ExecuteScalarAsync<long>("SELECT Id FROM GameRounds WHERE IdGame=10"));
        Assert.Equal(30L, await db.ExecuteScalarAsync<long>("SELECT Id FROM RoundQuestions WHERE IdGameRound=20"));
        await Assert.ThrowsAsync<SqliteException>(() => db.ExecuteAsync(
            "INSERT INTO Games(Name,Author) VALUES ('Invalid','test')"));
        await Assert.ThrowsAsync<SqliteException>(() => db.ExecuteAsync(
            "UPDATE Games SET IdGameMode=(SELECT Id FROM GameModes WHERE Tag='AKIBA_RUSH') WHERE Id=10"));
        await Assert.ThrowsAsync<SqliteException>(() => db.ExecuteAsync(
            "DELETE FROM GameModes WHERE Tag='AKIBA_QUEST'"));
        Assert.Empty(await db.QueryAsync("PRAGMA foreign_key_check"));
    }

    [Fact]
    public async Task InvalidLegacyStructure_RollsBackTheMigration()
    {
        await using var db = new SqliteConnection("Data Source=:memory:;Foreign Keys=True");
        await db.OpenAsync();
        await db.ExecuteAsync(LegacySchema);
        await db.ExecuteAsync("INSERT INTO Games(Name,Author) VALUES('Invalid','test')");
        await Assert.ThrowsAsync<SqliteException>(() => db.ExecuteAsync(MigrationSql()));
        // The script's BEGIN is SQL-managed, so explicitly roll back after a failed batch.
        await db.ExecuteAsync("ROLLBACK");
        Assert.Equal(0L, await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM GameModes"));
        Assert.Equal(0L, await db.ExecuteScalarAsync<long>(
            "SELECT COUNT(*) FROM pragma_table_info('Games') WHERE name='IdGameMode'"));
    }

    [Fact]
    public async Task LegacyRepository_ProtectsOtherModesAndArchivedGames()
    {
        var path = Path.Combine(Path.GetTempPath(), $"akiba-mvp-a-{Guid.NewGuid():N}.db");
        try
        {
            await using (var db = new SqliteConnection($"Data Source={path};Foreign Keys=True;Pooling=False"))
            {
                await db.OpenAsync();
                await db.ExecuteAsync(LegacySchema);
                await db.ExecuteAsync(MigrationSql());
                await db.ExecuteAsync(MigrationSql("002_MvpB_GameDraftConfigurations.sql"));
                await db.ExecuteAsync("""
                    INSERT INTO Games(Id,Name,Author,IdGameMode) VALUES
                        (11,'Rush','test',(SELECT Id FROM GameModes WHERE Tag='AKIBA_RUSH')),
                        (12,'Quest','test',(SELECT Id FROM GameModes WHERE Tag='AKIBA_QUEST')),
                        (13,'Archived','test',(SELECT Id FROM GameModes WHERE Tag='ARCADE'));
                    UPDATE Games SET IsArchived=1 WHERE Id=13;
                    """);
            }
            var repo = new GameRepository(new SqliteConnectionFactory(path), new AuditTrail(new TestActorProvider()));
            var ct = CancellationToken.None;
            Assert.Equal(3, (await repo.GetModesAsync(ct)).Count);
            Assert.Single(await repo.GetAllAsync(ct));
            Assert.Single(await repo.GetSummariesAsync(ct));
            Assert.Null(await repo.GetByIdAsync(11, ct));
            Assert.Null(await repo.GetByIdAsync(12, ct));
            Assert.Null(await repo.GetByIdAsync(13, ct));

            var request = new SaveGameRequest
            {
                Name = "Arcade edited",
                Rounds = [new SaveGameRoundRequest
                {
                    Position = 1,
                    Questions = [new SaveRoundQuestionRequest { Position = 1, IdQuestionAnswer = 8 }]
                }]
            };

            foreach (long protectedId in new long[] { 11, 12, 13 })
            {
                await Assert.ThrowsAsync<ApiConflictException>(
                    () => repo.SaveAsync(protectedId, request, "test", ct));
                Assert.False(await repo.DeleteAsync(protectedId, ct));
            }

            var key = await repo.SaveAsync(null, request, "test", ct);
            var created = await repo.GetByIdAsync(key, ct);
            Assert.NotNull(created);
            Assert.Equal(GameModeTags.Arcade, created!.ModeTag);
            Assert.Equal(1L, created.DraftRevision);

            await repo.SaveAsync(key, request, "test", ct);
            Assert.Equal(2L, (await repo.GetByIdAsync(key, ct))!.DraftRevision);
            Assert.True(await repo.DeleteAsync(key, ct));
            Assert.Null(await repo.GetByIdAsync(key, ct));
            await using var verify = new SqliteConnection($"Data Source={path};Foreign Keys=True;Pooling=False");
            await verify.OpenAsync();
            Assert.Equal(3L, await verify.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM AuditEvents"));
            Assert.Equal(3L, await verify.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM Games WHERE Id IN (11,12,13)"));
            Assert.Empty(await verify.QueryAsync("PRAGMA foreign_key_check"));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (File.Exists(path)) File.Delete(path);
        }
    }
}
