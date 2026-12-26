using System.Data;
using System.Text.Json;
using System.Text.Json.Serialization;
using AkibaQuiz.Application.Interfaces;
using AkibaQuiz.Application.Validation;
using AkibaQuiz.Contracts;
using AkibaQuiz.Contracts.Models;
using AkibaQuiz.Contracts.Models.Games;
using AkibaQuiz.Contracts.Requests;
using AkibaQuiz.Infrastructure;
using AkibaQuiz.Infrastructure.Auditing;
using AkibaQuiz.Infrastructure.Database;
using Dapper;
using Microsoft.Data.Sqlite;

namespace AkibaQuiz.Infrastructure.Repositories;

public sealed class MultimodeGameRepository(SqliteConnectionFactory factory, AuditTrail auditTrail)
    : IMultimodeGameRepository
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) }
    };

    private class DefinitionRow
    {
        public long Id { get; set; }
        public string Name { get; set; } = "";
        public string Author { get; set; } = "";
        public string? CreationDate { get; set; }
        public long IdGameMode { get; set; }
        public string ModeTag { get; set; } = "";
        public long DraftRevision { get; set; }
        public bool IsArchived { get; set; }
        public GameDefinition ToDefinition() => new(Id, Name, Author, CreationDate, IdGameMode, ModeTag, DraftRevision, IsArchived);
    }

    private sealed class DraftRow : DefinitionRow
    {
        public int? SchemaVersion { get; set; }
        public string? CommonJson { get; set; }
        public string? ModeJson { get; set; }
        public bool? LegacyCompatible { get; set; }
        public long? RoundId { get; set; }
        public int? RoundPosition { get; set; }
        public long? QuestionId { get; set; }
        public long? QuestionPosition { get; set; }
        public long? IdQuestionAnswer { get; set; }
        public long? IdQCMQuestion { get; set; }
        public long? IdListQuestionsAnswers { get; set; }
    }

    public async Task<IReadOnlyList<GameDefinition>> GetAllAsync(bool includeArchived, CancellationToken ct)
    {
        await using var db = await factory.OpenReadOnlyAsync(ct);
        var rows = await db.QueryAsync<DefinitionRow>(new CommandDefinition("""
            SELECT g.Id,g.Name,g.Author,g.CreationDate,g.IdGameMode,
                   m.Tag AS ModeTag,g.DraftRevision,g.IsArchived
            FROM Games g JOIN GameModes m ON m.Id=g.IdGameMode
            WHERE @includeArchived=1 OR g.IsArchived=0
            ORDER BY g.Name COLLATE NOCASE,g.Id;
            """, new { includeArchived }, cancellationToken: ct));
        return rows.Select(r => r.ToDefinition()).ToList();
    }

    public async Task<GameDraft?> GetByIdAsync(long id, CancellationToken ct)
    {
        await using var db = await factory.OpenReadOnlyAsync(ct);
        return await LoadDraftAsync(db, null, id, ct);
    }

    // One joined read gives a consistent relational/JSON snapshot. No HTTP DTO coupling.
    internal static async Task<GameDraft?> LoadDraftAsync(SqliteConnection db, IDbTransaction? tx,
        long id, CancellationToken ct)
    {
        var rows = (await db.QueryAsync<DraftRow>(new CommandDefinition("""
            SELECT g.Id,g.Name,g.Author,g.CreationDate,g.IdGameMode,
                   m.Tag AS ModeTag,g.DraftRevision,g.IsArchived,
                   d.SchemaVersion,d.CommonJson,d.ModeJson,d.LegacyCompatible,
                   r.Id AS RoundId,r.Position AS RoundPosition,
                   q.Id AS QuestionId,q.Position AS QuestionPosition,
                   q.IdQuestionAnswer,q.IdQCMQuestion,q.IdListQuestionsAnswers
            FROM Games g JOIN GameModes m ON m.Id=g.IdGameMode
            LEFT JOIN GameDraftConfigurations d ON d.IdGame=g.Id
            LEFT JOIN GameRounds r ON r.IdGame=g.Id
            LEFT JOIN RoundQuestions q ON q.IdGameRound=r.Id
            WHERE g.Id=@id ORDER BY r.Position,r.Id,q.Position,q.Id;
            """, new { id }, tx, cancellationToken: ct))).ToList();

        if (rows.Count == 0) return null;
        var first = rows[0];
        if (first.SchemaVersion != 1 || first.CommonJson is null || first.LegacyCompatible is null)
            throw new ApiConflictException($"Le brouillon #{id} est absent ou son schéma n'est pas pris en charge.");

        try
        {
            var common = ReadJson<CommonGameConfiguration>(first.CommonJson);
            ArcadeConfiguration? arcade = null;
            RushConfiguration? rush = null;
            QuestConfiguration? quest = null;

            switch (first.ModeTag)
            {
                case GameModeTags.Arcade:
                    if (first.ModeJson is not null)
                        throw new ApiConflictException("Une configuration Arcade ne doit pas dupliquer les manches en JSON.");
                    arcade = new ArcadeConfiguration
                    {
                        Rounds = rows.Where(r => r.RoundId.HasValue)
                            .GroupBy(r => r.RoundId!.Value)
                            .Select(round => new GameRoundModel
                            {
                                Id = round.Key, IdGame = id, Position = round.First().RoundPosition!.Value,
                                Questions = round.Where(q => q.QuestionId.HasValue).Select(q => new RoundQuestionModel
                                {
                                    Id = q.QuestionId!.Value, IdGameRound = round.Key, Position = q.QuestionPosition!.Value,
                                    IdQuestionAnswer = q.IdQuestionAnswer, IdQCMQuestion = q.IdQCMQuestion,
                                    IdListQuestionsAnswers = q.IdListQuestionsAnswers
                                }).ToList()
                            }).ToList()
                    };
                    break;
                case GameModeTags.Rush:
                    if (rows.Any(r => r.RoundId.HasValue)) throw new ApiConflictException("Un brouillon Rush contient des manches Arcade.");
                    rush = ReadJson<RushConfiguration>(first.ModeJson);
                    break;
                case GameModeTags.Quest:
                    if (rows.Any(r => r.RoundId.HasValue)) throw new ApiConflictException("Un brouillon Quest contient des manches Arcade.");
                    quest = ReadJson<QuestConfiguration>(first.ModeJson);
                    break;
                default:
                    throw new ApiConflictException($"Mode non pris en charge pour le jeu #{id}.");
            }

            return new GameDraft
            {
                Game = first.ToDefinition(),
                Common = common,
                ConfigurationSchemaVersion = first.SchemaVersion.Value,
                LegacyCompatible = first.LegacyCompatible.Value,
                Arcade = arcade, Rush = rush, Quest = quest
            };
        }
        catch (JsonException)
        {
            throw new ApiConflictException($"Configuration JSON invalide pour le jeu #{id}.");
        }
    }

    private static T ReadJson<T>(string? json) where T : class
        => json is null ? throw new JsonException("Configuration absente.")
            : JsonSerializer.Deserialize<T>(json, JsonOptions) ?? throw new JsonException("Configuration nulle.");

    public async Task<GameDraft> SaveAsync(long? id, SaveMultimodeGameRequest request, string author, CancellationToken ct)
    {
        // Enforce the invariants even if this repository is called directly.
        MultimodeGameValidator.Validate(id, request, author);
        var commonJson = JsonSerializer.Serialize(request.Common, JsonOptions);
        string? modeJson = request.ModeTag switch
        {
            GameModeTags.Arcade => null,
            GameModeTags.Rush => JsonSerializer.Serialize(request.Rush!, JsonOptions),
            GameModeTags.Quest => JsonSerializer.Serialize(request.Quest!, JsonOptions),
            _ => throw new ApiValidationException("Mode inconnu.")
        };
        bool legacyCompatible = MultimodeGameValidator.IsLegacyCompatible(request);
        var arcade = request.Arcade is null ? null : new SaveGameRequest
        {
            Name = request.Name,
            Rounds = request.Arcade.Rounds
        };

        await using var db = await factory.OpenAsync(ct);
        await using var tx = await db.BeginTransactionAsync(ct);
        var modeId = await db.ExecuteScalarAsync<long?>(new CommandDefinition(
            "SELECT Id FROM GameModes WHERE Tag=@tag;", new { tag = request.ModeTag }, tx, cancellationToken: ct))
            ?? throw new ApiValidationException("Mode absent du référentiel.");

        if (arcade is not null)
            await ArcadeDraftPersistence.ValidateQuestions(db, tx, arcade, ct);

        var before = await auditTrail.CaptureAsync(db, tx, AuditEntityType.Game, id, ct);
        long gameId;
        GameDraft? previous = null;
        if (id.HasValue)
        {
            var current = await LoadDraftAsync(db, tx, id.Value, ct);
            if (current is null) throw new KeyNotFoundException("Game introuvable.");
            if (current.Game.IsArchived) throw new ApiConflictException("Un jeu archivé ne peut pas être modifié.");
            if (current.Game.IdGameMode != modeId) throw new ApiConflictException("Le mode du jeu est immuable.");
            if (current.Game.DraftRevision != request.ExpectedDraftRevision)
                throw new ApiConflictException("Le brouillon a changé. Recharger sa révision avant de modifier.");
            gameId = id.Value;
            previous = current;

            var changed = await db.ExecuteAsync(new CommandDefinition("""
                UPDATE Games SET Name=@name,DraftRevision=DraftRevision+1
                WHERE Id=@gameId AND IdGameMode=@modeId AND IsArchived=0
                  AND DraftRevision=@expected;
                """, new { name = request.Name.Trim(), gameId, modeId, expected = request.ExpectedDraftRevision },
                tx, cancellationToken: ct));
            if (changed != 1) throw new ApiConflictException("Conflit de révision du brouillon.");
        }
        else
        {
            gameId = await db.ExecuteScalarAsync<long>(new CommandDefinition("""
                INSERT INTO Games (Name,Author,CreationDate,IdGameMode)
                VALUES (@name,@author,@now,@modeId) RETURNING Id;
                """, new { name = request.Name.Trim(), author, now = SqlHelpers.Now(), modeId },
                tx, cancellationToken: ct));
        }

        await db.ExecuteAsync(new CommandDefinition("""
            INSERT INTO GameDraftConfigurations(IdGame,SchemaVersion,CommonJson,ModeJson,LegacyCompatible)
            VALUES(@gameId,1,@commonJson,@modeJson,@legacyCompatible)
            ON CONFLICT(IdGame) DO UPDATE SET
                SchemaVersion=excluded.SchemaVersion,
                CommonJson=excluded.CommonJson,ModeJson=excluded.ModeJson,
                LegacyCompatible=excluded.LegacyCompatible;
            """, new { gameId, commonJson, modeJson, legacyCompatible }, tx, cancellationToken: ct));

        if (arcade is not null)
            await ArcadeDraftPersistence.ReplaceRoundsAsync(db, tx, gameId, arcade, ct);

        if (previous is not null && BoardGameplayRules.IsBoardMode(request.ModeTag)
            && SameBoardStructure(previous, request))
        {
            var aligned = await AlignBoardDraftsAsync(db, tx, previous, request, ct);
            if (aligned.gameplay > 0)
                await auditTrail.RecordBoardAssociationAsync(db, tx, gameId,
                    JsonSerializer.Serialize(new { operation="AutomaticBoardAssociation",
                        oldGameRevision=previous.Game.DraftRevision, newGameRevision=previous.Game.DraftRevision+1,
                        gameplayAdvanced=aligned.gameplay, rulesAdvanced=aligned.rules }), ct);
        }

        var after = await auditTrail.CaptureAsync(db, tx, AuditEntityType.Game, gameId, ct);
        await auditTrail.RecordAsync(db, tx, AuditEntityType.Game, gameId,
            id.HasValue ? AuditOperation.Update : AuditOperation.Create, before, after, ct);

        var result = await LoadDraftAsync(db, tx, gameId, ct)
            ?? throw new InvalidOperationException("Brouillon non relu après enregistrement.");
        await tx.CommitAsync(ct);
        return result;
    }

    // Only non-spatial changes are carried forward. Previously stale associations
    // are never repaired implicitly; physical and Quest objective changes require review.
    private static bool SameBoardStructure(GameDraft previous, SaveMultimodeGameRequest request)
    {
        if (previous.Rush is { } rush && request.Rush is { } nextRush)
            return rush.Board.BoardLayoutVersionId == nextRush.Board.BoardLayoutVersionId;
        if (previous.Quest is not { } quest || request.Quest is not { } nextQuest) return false;
        return quest.Board.BoardLayoutVersionId == nextQuest.Board.BoardLayoutVersionId
            && quest.Objective.FinishCellId == nextQuest.Objective.FinishCellId
            && quest.Objective.Stages.Select(x => (x.Id,x.Kind))
                .SequenceEqual(nextQuest.Objective.Stages.Select(x => (x.Id,x.Kind)));
    }

    private static async Task<(int gameplay,int rules)> AlignBoardDraftsAsync(SqliteConnection db,
        IDbTransaction tx, GameDraft previous, SaveMultimodeGameRequest request, CancellationToken ct)
    {
        // Historical installations and isolated tests may predate the F6/H tables.
        var tables = (await db.QueryAsync<string>(new CommandDefinition("""
            SELECT name FROM sqlite_master WHERE type='table'
            AND name IN ('BoardGameplayDrafts','BoardLayouts','BoardRuleDrafts')
            """, transaction:tx, cancellationToken:ct))).ToHashSet();
        if (!tables.Contains("BoardGameplayDrafts") || !tables.Contains("BoardLayouts")) return (0,0);
        var args = new { id=previous.Game.Id, old=previous.Game.DraftRevision,
            next=previous.Game.DraftRevision+1, now=SqlHelpers.Now() };
        var gameplay = await db.ExecuteAsync(new CommandDefinition("""
            UPDATE BoardGameplayDrafts SET GameRevision=@next,Revision=Revision+1,UpdatedAtUtc=@now
            WHERE IdGame=@id AND GameRevision=@old
            AND EXISTS (SELECT 1 FROM BoardLayouts b WHERE b.Id=BoardGameplayDrafts.IdBoard AND b.Revision=BoardGameplayDrafts.BoardRevision)
            """,args,tx,cancellationToken:ct));
        if (gameplay!=1 || !tables.Contains("BoardRuleDrafts")) return (gameplay,0);

        // Validate existing timings/rank count against the new settings before advancing.
        var json = await db.QuerySingleOrDefaultAsync<string>(new CommandDefinition("""
            SELECT r.ConfigurationJson FROM BoardRuleDrafts r JOIN BoardGameplayDrafts f ON f.IdGame=r.IdGame
            WHERE r.IdGame=@id AND r.GameRevision=@old AND f.GameRevision=@next
            AND r.IdBoard=f.IdBoard AND r.BoardRevision=f.BoardRevision AND r.GameplayRevision=f.Revision-1
            """,args,tx,cancellationToken:ct));
        if (json is null) return (gameplay,0);
        try
        {
            var rules = ReadJson<AkibaQuiz.Contracts.Models.Boards.BoardRuleConfiguration>(json);
            BoardRuleValidator.Validate(rules);
            BoardRuleValidator.ValidateModeAndTime(rules, request.ModeTag,
                request.Rush?.Board.TurnTimeLimitSeconds ?? request.Quest?.Board.TurnTimeLimitSeconds,
                request.Common.MaximumPlayers);
        }
        catch (JsonException) { return (gameplay,0); }
        catch (ApiValidationException) { return (gameplay,0); }
        var advanced = await db.ExecuteAsync(new CommandDefinition("""
            UPDATE BoardRuleDrafts SET GameRevision=@next,GameplayRevision=GameplayRevision+1,
                Revision=Revision+1,UpdatedAtUtc=@now
            WHERE IdGame=@id AND GameRevision=@old
            AND EXISTS (SELECT 1 FROM BoardGameplayDrafts f WHERE f.IdGame=@id AND f.GameRevision=@next
                AND f.IdBoard=BoardRuleDrafts.IdBoard AND f.BoardRevision=BoardRuleDrafts.BoardRevision
                AND f.Revision=BoardRuleDrafts.GameplayRevision+1)
            """,args,tx,cancellationToken:ct));
        return (gameplay,advanced);
    }

}
