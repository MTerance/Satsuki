using AkibaQuiz.Application.Interfaces;
using AkibaQuiz.Contracts;
using AkibaQuiz.Contracts.Models;
using AkibaQuiz.Contracts.Requests;
using AkibaQuiz.Infrastructure;
using AkibaQuiz.Infrastructure.Auditing;
using AkibaQuiz.Infrastructure.Database;
using Dapper;
using Microsoft.Data.Sqlite;

namespace AkibaQuiz.Infrastructure.Repositories;

public sealed class GameRepository(SqliteConnectionFactory factory, AuditTrail auditTrail) : IGameRepository
{
    private sealed class GameRow
    {
        public long Id { get; set; }
        public string Name { get; set; } = "";
        public string Author { get; set; } = "";
        public string? CreationDate { get; set; }
        public long IdGameMode { get; set; }
        public string ModeTag { get; set; } = string.Empty;
        public long DraftRevision { get; set; }
        public bool IsArchived { get; set; }
    }

    private sealed class RoundRow
    {
        public long Id { get; set; }
        public long Position { get; set; }
        public long IdGame { get; set; }
    }

    private sealed class QuestionRow
    {
        public long Id { get; set; }
        public long Position { get; set; }
        public long IdGameRound { get; set; }
        public long? IdQuestionAnswer { get; set; }
        public long? IdQCMQuestion { get; set; }
        public long? IdListQuestionsAnswers { get; set; }
    }

    public async Task<IReadOnlyList<GameModeModel>> GetModesAsync(CancellationToken ct)
    {
        const string sql = """
            SELECT Id, Name, Tag FROM GameModes ORDER BY Id;
            """;
        await using var db = await factory.OpenReadOnlyAsync(ct);
        return (await db.QueryAsync<GameModeModel>(new CommandDefinition(
            sql, cancellationToken: ct))).ToList();
    }

    public async Task<IReadOnlyList<GameModel>> GetAllAsync(CancellationToken ct)
    {
        await using var db = await factory.OpenAsync(ct);
        var ids = await db.QueryAsync<long>(new CommandDefinition(
            """
            SELECT g.Id FROM Games g
            JOIN GameModes gm ON gm.Id = g.IdGameMode
            WHERE gm.Tag = @arcade AND g.IsArchived = 0
            ORDER BY g.Id;
            """,
            new { arcade = GameModeTags.Arcade }, cancellationToken: ct));
        var list = new List<GameModel>();
        foreach (var id in ids)
        {
            var game = await Load(db, id, ct);
            if (game is not null)
                list.Add(game);
        }
        return list;
    }

    public async Task<GameModel?> GetByIdAsync(long id, CancellationToken ct)
    {
        await using var db = await factory.OpenAsync(ct);
        return await Load(db, id, ct);
    }

    public async Task<IReadOnlyList<GameSummaryModel>> GetSummariesAsync(CancellationToken ct)
    {
        const string sql = """
            SELECT g.Id, g.Name, g.IdGameMode, gm.Tag AS ModeTag, g.DraftRevision,
              (SELECT COUNT(*) FROM GameRounds gr WHERE gr.IdGame=g.Id) AS RoundCount,
              (SELECT COUNT(*) FROM RoundQuestions rq
                 JOIN GameRounds gr ON gr.Id=rq.IdGameRound
                WHERE gr.IdGame=g.Id) AS QuestionCount
            FROM Games g
            JOIN GameModes gm ON gm.Id = g.IdGameMode
            WHERE gm.Tag = @arcade AND g.IsArchived = 0
            ORDER BY g.Name COLLATE NOCASE, g.Id;
            """;
        await using var db = await factory.OpenAsync(ct);
        return (await db.QueryAsync<GameSummaryModel>(new CommandDefinition(
            sql, new { arcade = GameModeTags.Arcade }, cancellationToken: ct))).ToList();
    }
    private static async Task<GameModel?> Load(
    SqliteConnection db,
    long id,
    CancellationToken ct)
    {
        // ==========================================
        // 1. Chargement du Game
        // ==========================================

        var game = await db.QuerySingleOrDefaultAsync<GameRow>(
            new CommandDefinition(
                """
            SELECT g.Id, g.Name, g.Author, g.CreationDate,
                   g.IdGameMode, gm.Tag AS ModeTag, g.DraftRevision, g.IsArchived
            FROM Games g
            JOIN GameModes gm ON gm.Id = g.IdGameMode
            WHERE g.Id = @id AND gm.Tag = @arcade AND g.IsArchived = 0;
            """,
                new { id, arcade = GameModeTags.Arcade },
                cancellationToken: ct));

        if (game is null)
            return null;

        // ==========================================
        // 2. Chargement des manches
        // ==========================================

        var rounds = (
            await db.QueryAsync<RoundRow>(
                new CommandDefinition(
                    """
                SELECT Id, IdGame, Position
                FROM GameRounds
                WHERE IdGame = @id
                ORDER BY Position, Id;
                """,
                    new { id },
                    cancellationToken: ct))
        ).ToList();

        // ==========================================
        // 3. Chargement groupe des questions
        // ==========================================

        var questionRows = await db.QueryAsync<QuestionRow>(
            new CommandDefinition(
                """
            SELECT
                rq.Id,
                rq.IdGameRound,
                rq.Position,
                rq.IdQuestionAnswer,
                rq.IdQCMQuestion,
                rq.IdListQuestionsAnswers
            FROM RoundQuestions rq
            INNER JOIN GameRounds gr
                ON gr.Id = rq.IdGameRound
            WHERE gr.IdGame = @id
            ORDER BY
                rq.IdGameRound,
                rq.Position,
                rq.Id;
            """,
                new { id },
                cancellationToken: ct));

        // ==========================================
        // 4. Indexation en memoire
        // ==========================================

        var questionsByRound = questionRows.ToLookup(
            q => q.IdGameRound);

        // ==========================================
        // 5. Reconstruction du modele
        // ==========================================

        var gameRounds = rounds
            .Select(round => new GameRoundModel
            {
                Id = round.Id,
                IdGame = round.IdGame,

                Position = checked((int)round.Position),

                Questions = questionsByRound[round.Id]
                    .Select(q => new RoundQuestionModel
                    {
                        Id = q.Id,
                        IdGameRound = q.IdGameRound,
                        Position = q.Position,

                        IdQuestionAnswer =
                            q.IdQuestionAnswer,

                        IdQCMQuestion =
                            q.IdQCMQuestion,

                        IdListQuestionsAnswers =
                            q.IdListQuestionsAnswers
                    })
                    .ToList()
            })
            .ToList();

        return new GameModel
        {
            Id = game.Id,
            Name = game.Name,
            Author = game.Author,
            CreationDate = game.CreationDate,
            IdGameMode = game.IdGameMode,
            ModeTag = game.ModeTag,
            DraftRevision = game.DraftRevision,
            IsArchived = game.IsArchived,
            Rounds = gameRounds
        };
    }

    private static async Task ValidateQuestions(SqliteConnection db, System.Data.IDbTransaction tx,
        SaveGameRequest value, CancellationToken ct)
    {
        foreach (var round in value.Rounds)
            foreach (var q in round.Questions)
            {
                if (q.IdQuestionAnswer is long qa)
                    await SqlHelpers.Require(db, tx, "QuestionsAnswers", qa, ct);
                if (q.IdQCMQuestion is long qcm)
                    await SqlHelpers.Require(db, tx, "QCMQuestion", qcm, ct);
            }
    }

    public async Task<long> SaveAsync(long? id, SaveGameRequest value, string author, CancellationToken ct)
    {
        await using var db = await factory.OpenAsync(ct);
        await using var tx = await db.BeginTransactionAsync(ct);

        var before = await auditTrail.CaptureAsync(db, tx, AuditEntityType.Game, id, ct);

        if (id.HasValue && before is null)
            throw new KeyNotFoundException("Game introuvable.");
        if (id.HasValue && !await IsLegacyArcadeAsync(db, tx, id.Value, ct))
            throw new ApiConflictException("Ce jeu ne peut pas être modifié via le contrat Arcade historique.");

        await ValidateQuestions(db, tx, value, ct);
        long key;
        if (id.HasValue)
        {
            key = id.Value;
            var n = await db.ExecuteAsync(new CommandDefinition(
                """
                UPDATE Games SET Name=@name, DraftRevision=DraftRevision+1
                WHERE Id=@key AND IsArchived=0
                  AND IdGameMode=(SELECT Id FROM GameModes WHERE Tag=@arcade);
                """,
                new { name = value.Name.Trim(), key, arcade = GameModeTags.Arcade },
                tx, cancellationToken: ct));
            if (n == 0) throw new KeyNotFoundException("Game introuvable");
            await db.ExecuteAsync(new CommandDefinition(
                "DELETE FROM RoundQuestions WHERE IdGameRound IN(SELECT Id FROM GameRounds WHERE IdGame=@key); " +
                "DELETE FROM GameRounds WHERE IdGame=@key", new { key }, tx, cancellationToken: ct));
        }
        else
        {
            key = await db.ExecuteScalarAsync<long>(new CommandDefinition(
                """
                INSERT INTO Games(Name,Author,CreationDate,IdGameMode)
                VALUES(@name,@author,@now,(SELECT Id FROM GameModes WHERE Tag=@arcade))
                RETURNING Id;
                """,
                new { name = value.Name.Trim(), author, now = SqlHelpers.Now(),
                      arcade = GameModeTags.Arcade }, tx, cancellationToken: ct));
        }
        foreach (var round in value.Rounds.OrderBy(r => r.Position))
        {
            var roundId = await db.ExecuteScalarAsync<long>(new CommandDefinition(
                "INSERT INTO GameRounds(Position,IdGame) VALUES(@position,@key) RETURNING Id",
                new { position = round.Position, key }, tx, cancellationToken: ct));
            foreach (var q in round.Questions.OrderBy(q => q.Position))
                await db.ExecuteAsync(new CommandDefinition(
                    "INSERT INTO RoundQuestions(Position,IdGameRound,IdQuestionAnswer,IdQCMQuestion,IdListQuestionsAnswers) " +
                    "VALUES(@position,@roundId,@qa,@qcm,NULL)",
                    new { position = q.Position, roundId, qa = q.IdQuestionAnswer, qcm = q.IdQCMQuestion },
                    tx, cancellationToken: ct));
        }
        var after = await auditTrail.CaptureAsync(db, tx, AuditEntityType.Game, key, ct);

        await auditTrail.RecordAsync(db, tx, AuditEntityType.Game, key, id.HasValue
                ? AuditOperation.Update
                : AuditOperation.Create,
            before, after, ct);
        await tx.CommitAsync(ct);
        return key;
    }

    private static async Task<bool> IsLegacyArcadeAsync(
        SqliteConnection db, System.Data.IDbTransaction tx, long id, CancellationToken ct)
    {
        var count = await db.ExecuteScalarAsync<long>(new CommandDefinition(
            """
            SELECT COUNT(*) FROM Games g
            JOIN GameModes gm ON gm.Id = g.IdGameMode
            WHERE g.Id=@id AND gm.Tag=@arcade AND g.IsArchived=0;
            """,
            new { id, arcade = GameModeTags.Arcade }, tx, cancellationToken: ct));
        return count == 1;
    }

    public async Task<bool> DeleteAsync(long id, CancellationToken ct)
    {
        await using var db = await factory.OpenAsync(ct);
        await using var tx = await db.BeginTransactionAsync(ct);
        var before = await auditTrail.CaptureAsync(
            db,
            tx,
            AuditEntityType.Game,
            id,
            ct);

        if (before is null || !await IsLegacyArcadeAsync(db, tx, id, ct))
            return false;
        await db.ExecuteAsync(new CommandDefinition(
            "DELETE FROM RoundQuestions WHERE IdGameRound IN(SELECT Id FROM GameRounds WHERE IdGame=@id); " +
            "DELETE FROM GameRounds WHERE IdGame=@id; DELETE FROM Games WHERE Id=@id",
            new { id }, tx, cancellationToken: ct));

        await auditTrail.RecordAsync(db, tx, AuditEntityType.Game, id,
            AuditOperation.Delete, before, null, ct);
        await tx.CommitAsync(ct);
        return true;
    }
}
