using System.Data;
using System.Text.Json;
using System.Text.Json.Serialization;
using AkibaQuiz.Application.Interfaces;
using AkibaQuiz.Application.Validation;
using AkibaQuiz.Contracts;
using AkibaQuiz.Contracts.Models.Challenges;
using AkibaQuiz.Contracts.Requests;
using AkibaQuiz.Infrastructure.Auditing;
using AkibaQuiz.Infrastructure.Database;
using AkibaQuiz.Infrastructure;
using Dapper;
using Microsoft.Data.Sqlite;

namespace AkibaQuiz.Infrastructure.Repositories;

public sealed class ChallengeRepository(SqliteConnectionFactory factory, IAuditActorProvider actorProvider)
    : IChallengeRepository
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private sealed class SpecificConfiguration
    {
        public SpecificConfiguration() { }
        public EstimationConfiguration? Estimation { get; set; }
        public VideoExtractConfiguration? Video { get; set; }
    }

    private sealed class TypeRow
    {
        public string Code { get; set; } = "";
        public string Name { get; set; } = "";
        public string Family { get; set; } = "";
        public string ModeTag { get; set; } = "";
    }

    private class SummaryRow
    {
        public long Id { get; set; }
        public string Name { get; set; } = "";
        public string TypeCode { get; set; } = "";
        public long Revision { get; set; }
        public bool IsArchived { get; set; }
        public string? ModeTag { get; set; }
    }

    private sealed class DraftRow : SummaryRow
    {
        public long? IdQuestionAnswer { get; set; }
        public long? IdQCMQuestion { get; set; }
        public long? IdMedia { get; set; }
        public long? BaseChallengeId { get; set; }
        public int SchemaVersion { get; set; }
        public string ConfigurationJson { get; set; } = "";
        public string Author { get; set; } = "";
        public string CreatedAtUtc { get; set; } = "";
        public string UpdatedAtUtc { get; set; } = "";
    }

    private sealed class DependencyRow
    {
        public long Id { get; set; }
        public string? ModeTag { get; set; }
    }

    private static ChallengeSummary Summary(IEnumerable<SummaryRow> rows)
    {
        var first = rows.First();
        var tags = rows.Where(x => x.ModeTag is not null).Select(x => x.ModeTag!)
            .Distinct(StringComparer.Ordinal).ToList();
        if (tags.Count == 0) throw new ApiConflictException($"Compatibilité absente pour l'épreuve #{first.Id}.");
        return new ChallengeSummary(first.Id, first.Name, first.TypeCode, first.Revision, first.IsArchived, tags);
    }

    public async Task<IReadOnlyList<ChallengeTypeModel>> GetTypesAsync(CancellationToken ct)
    {
        await using var db = await factory.OpenReadOnlyAsync(ct);
        var rows = await db.QueryAsync<TypeRow>(new CommandDefinition("""
            SELECT t.Code,t.Name,t.Family,m.Tag AS ModeTag
            FROM ChallengeTypes t JOIN ChallengeTypeModes tm ON tm.TypeCode=t.Code
            JOIN GameModes m ON m.Id=tm.IdGameMode
            ORDER BY t.rowid,m.Id;
            """, cancellationToken: ct));
        return rows.GroupBy(r => r.Code).Select(group => new ChallengeTypeModel(group.Key,
            group.First().Name, group.First().Family, group.Select(r => r.ModeTag).ToList())).ToList();
    }

    public async Task<ChallengePage> SearchAsync(ChallengeSearchQuery query, CancellationToken ct)
    {
        ChallengeValidator.ValidateSearch(query);
        var p = new
        {
            text = query.Text?.Trim() ?? "",
            type = query.TypeCode ?? "",
            mode = query.ModeTag ?? "",
            status = query.Status,
            baseOnly = query.BaseOnly,
            size = query.PageSize,
            offset = ((long)query.Page - 1) * query.PageSize
        };
        const string filter = """
            WHERE (@text='' OR instr(lower(c.Name),lower(@text))>0)
              AND (@type='' OR c.TypeCode=@type)
              AND (@status='all' OR c.IsArchived=CASE WHEN @status='archived' THEN 1 ELSE 0 END)
              AND (@baseOnly=0 OR c.TypeCode NOT IN ('RISK','ALL_OR_NOTHING'))
              AND (@mode='' OR EXISTS(
                    SELECT 1 FROM ChallengeModes cm JOIN GameModes gm ON gm.Id=cm.IdGameMode
                    WHERE cm.IdChallenge=c.Id AND gm.Tag=@mode))
            """;
        await using var db = await factory.OpenReadOnlyAsync(ct);
        // A deferred transaction gives count and page the same read snapshot.
        await using var tx = db.BeginTransaction(deferred: true);
        var count = await db.ExecuteScalarAsync<long>(new CommandDefinition(
            $"SELECT count(*) FROM Challenges c {filter};", p, tx, cancellationToken: ct));
        var rows = await db.QueryAsync<SummaryRow>(new CommandDefinition($"""
            WITH page AS (
                SELECT c.Id,c.Name,c.TypeCode,c.Revision,c.IsArchived FROM Challenges c
                {filter}
                ORDER BY c.Name COLLATE NOCASE,c.Id LIMIT @size OFFSET @offset
            )
            SELECT page.*,gm.Tag AS ModeTag FROM page
            LEFT JOIN ChallengeModes cm ON cm.IdChallenge=page.Id
            LEFT JOIN GameModes gm ON gm.Id=cm.IdGameMode
            ORDER BY page.Name COLLATE NOCASE,page.Id,gm.Id;
            """, p, tx, cancellationToken: ct));
        var items = rows.GroupBy(r => r.Id).Select(g => Summary(g)).ToList();
        await tx.CommitAsync(ct);
        return new ChallengePage(items, count, query.Page, query.PageSize);
    }

    public async Task<ChallengeDraft?> GetByIdAsync(long id, CancellationToken ct)
    {
        await using var db = await factory.OpenReadOnlyAsync(ct);
        return await LoadAsync(db, null, id, ct);
    }

    private static async Task<ChallengeDraft?> LoadAsync(SqliteConnection db, IDbTransaction? tx, long id, CancellationToken ct)
    {
        var rows = (await db.QueryAsync<DraftRow>(new CommandDefinition("""
            SELECT c.*,gm.Tag AS ModeTag FROM Challenges c
            LEFT JOIN ChallengeModes cm ON cm.IdChallenge=c.Id
            LEFT JOIN GameModes gm ON gm.Id=cm.IdGameMode
            WHERE c.Id=@id ORDER BY gm.Id;
            """, new { id }, tx, cancellationToken: ct))).ToList();
        if (rows.Count == 0) return null;
        var first = rows[0];
        if (first.SchemaVersion != 1) throw new ApiConflictException("Version de configuration d'épreuve non prise en charge.");
        SpecificConfiguration config;
        try
        {
            config = JsonSerializer.Deserialize<SpecificConfiguration>(first.ConfigurationJson, JsonOptions)
                ?? throw new JsonException();
        }
        catch (JsonException)
        {
            throw new ApiConflictException($"Configuration d'épreuve #{id} invalide.");
        }
        return new ChallengeDraft
        {
            Challenge = Summary(rows),
            ConfigurationSchemaVersion = first.SchemaVersion,
            IdQuestionAnswer = first.IdQuestionAnswer, IdQCMQuestion = first.IdQCMQuestion,
            IdMedia = first.IdMedia, BaseChallengeId = first.BaseChallengeId,
            Estimation = config.Estimation, Video = config.Video,
            Author = first.Author, CreatedAtUtc = first.CreatedAtUtc, UpdatedAtUtc = first.UpdatedAtUtc
        };
    }

    public async Task<ChallengeDraft> SaveAsync(long? id, SaveChallengeRequest request, CancellationToken ct)
    {
        ChallengeValidator.Validate(id, request);
        var actor = actorProvider.GetCurrent();
        if (string.IsNullOrWhiteSpace(actor.ActorId) || actor.ActorId.Length > 128)
            throw new InvalidOperationException("Identifiant d'auteur invalide.");

        try
        {
            await using var db = await factory.OpenAsync(ct);
            await using var tx = await db.BeginTransactionAsync(ct);
            ChallengeDraft? before = null;
            if (id.HasValue)
            {
                before = await LoadAsync(db, tx, id.Value, ct) ?? throw new KeyNotFoundException("Épreuve introuvable.");
                if (before.Challenge.TypeCode != request.TypeCode)
                    throw new ApiConflictException("Le type d'une épreuve est immuable.");
                if (before.Challenge.Revision != request.ExpectedRevision)
                    throw new ApiConflictException("L'épreuve a changé. Rechargez sa révision.");
            }

            var modeIds = (await db.QueryAsync<long>(new CommandDefinition("""
                SELECT gm.Id FROM ChallengeTypeModes tm JOIN GameModes gm ON gm.Id=tm.IdGameMode
                WHERE tm.TypeCode=@type AND gm.Tag IN @tags ORDER BY gm.Id;
                """, new { type = request.TypeCode, tags = request.ModeTags }, tx, cancellationToken: ct))).ToList();
            if (modeIds.Count != request.ModeTags.Count)
                throw new ApiValidationException("Compatibilité non autorisée par le référentiel.");

            await ChallengeReferenceGuard.ValidateAsync(db, tx, request.TypeCode, request.IdQuestionAnswer,
                request.IdQCMQuestion, request.IdMedia, request.IsArchived, ct);

            if (request.BaseChallengeId.HasValue)
            {
                var basis = await LoadAsync(db, tx, request.BaseChallengeId.Value, ct)
                    ?? throw new ApiValidationException("Épreuve de base introuvable.");
                if (ChallengeTypeCodes.IsMechanic(basis.Challenge.TypeCode))
                    throw new ApiValidationException("Une mécanique ne peut pas envelopper une autre mécanique.");
                if (!request.IsArchived && (basis.Challenge.IsArchived ||
                    request.ModeTags.Except(basis.Challenge.ModeTags, StringComparer.Ordinal).Any()))
                    throw new ApiConflictException("Épreuve de base archivée ou non compatible avec les modes choisis.");
            }

            if (id.HasValue)
            {
                var dependents = await db.QueryAsync<DependencyRow>(new CommandDefinition("""
                    SELECT c.Id,gm.Tag AS ModeTag FROM Challenges c
                    LEFT JOIN ChallengeModes cm ON cm.IdChallenge=c.Id
                    LEFT JOIN GameModes gm ON gm.Id=cm.IdGameMode
                    WHERE c.BaseChallengeId=@id AND c.IsArchived=0;
                    """, new { id }, tx, cancellationToken: ct));
                foreach (var dependency in dependents)
                {
                    if (request.IsArchived || dependency.ModeTag is null || !request.ModeTags.Contains(dependency.ModeTag, StringComparer.Ordinal))
                        throw new ApiConflictException($"Modification incompatible avec l'épreuve dépendante #{dependency.Id}.");
                }
            }

            var config = JsonSerializer.Serialize(new SpecificConfiguration
            {
                Estimation = request.Estimation, Video = request.Video
            }, JsonOptions);
            var p = new
            {
                id, name = request.Name.Trim(), type = request.TypeCode, expected = request.ExpectedRevision,
                request.IsArchived, request.IdQuestionAnswer, request.IdQCMQuestion, request.IdMedia,
                request.BaseChallengeId, config, author = actor.ActorId, now = SqlHelpers.Now()
            };
            long key;
            if (id.HasValue)
            {
                var count = await db.ExecuteAsync(new CommandDefinition("""
                    UPDATE Challenges SET Name=@name,Revision=Revision+1,IsArchived=@IsArchived,
                        IdQuestionAnswer=@IdQuestionAnswer,IdQCMQuestion=@IdQCMQuestion,IdMedia=@IdMedia,
                        BaseChallengeId=@BaseChallengeId,ConfigurationJson=@config,UpdatedAtUtc=@now
                    WHERE Id=@id AND TypeCode=@type AND Revision=@expected;
                    """, p, tx, cancellationToken: ct));
                if (count != 1) throw new ApiConflictException("Conflit de révision d'épreuve.");
                key = id.Value;
            }
            else
            {
                key = await db.ExecuteScalarAsync<long>(new CommandDefinition("""
                    INSERT INTO Challenges(Name,TypeCode,IsArchived,IdQuestionAnswer,IdQCMQuestion,IdMedia,
                        BaseChallengeId,ConfigurationJson,Author,CreatedAtUtc,UpdatedAtUtc)
                    VALUES(@name,@type,@IsArchived,@IdQuestionAnswer,@IdQCMQuestion,@IdMedia,
                        @BaseChallengeId,@config,@author,@now,@now) RETURNING Id;
                    """, p, tx, cancellationToken: ct));
            }

            await db.ExecuteAsync(new CommandDefinition("DELETE FROM ChallengeModes WHERE IdChallenge=@key;",
                new { key }, tx, cancellationToken: ct));
            foreach (var modeId in modeIds)
            {
                await db.ExecuteAsync(new CommandDefinition("""
                    INSERT INTO ChallengeModes(IdChallenge,TypeCode,IdGameMode) VALUES(@key,@type,@modeId);
                    """, new { key, type = request.TypeCode, modeId }, tx, cancellationToken: ct));
            }

            var result = await LoadAsync(db, tx, key, ct)
                ?? throw new InvalidOperationException("Épreuve non relue après enregistrement.");
            var details = JsonSerializer.Serialize(new
            {
                oldName = before?.Challenge.Name, newName = result.Challenge.Name,
                oldRevision = before?.Challenge.Revision, newRevision = result.Challenge.Revision,
                oldArchived = before?.Challenge.IsArchived, newArchived = result.Challenge.IsArchived,
                oldModes = before?.Challenge.ModeTags, newModes = result.Challenge.ModeTags
            });
            await AuditSqlWriter.WriteAsync(db, tx, actor, "Challenge", key,
                id.HasValue ? "Update" : "Create", ct, details);
            await tx.CommitAsync(ct);
            return result;
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode == 19)
        {
            throw new ApiConflictException("Contrainte SQLite : référence ou configuration d'épreuve incompatible.");
        }
    }
}
