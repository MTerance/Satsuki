using System.Data;
using AkibaQuiz.Contracts;
using AkibaQuiz.Contracts.Models.Challenges;
using AkibaQuiz.Infrastructure;
using Dapper;
using Microsoft.Data.Sqlite;

namespace AkibaQuiz.Infrastructure.Repositories;

// The same checks run in the challenge transaction and after legacy question
// edits have fully replaced their answers/media links, but before commit.
internal static class ChallengeReferenceGuard
{
    private sealed class Proposition
    {
        public string Answer { get; set; } = "";
        public string IsTrue { get; set; } = "";
    }

    private sealed class ReferenceRow
    {
        public long Id { get; set; }
        public string TypeCode { get; set; } = "";
        public long? IdQuestionAnswer { get; set; }
        public long? IdQCMQuestion { get; set; }
        public long? IdMedia { get; set; }
    }

    public static async Task ValidateAsync(SqliteConnection db, IDbTransaction tx, string type,
        long? qa, long? qcm, long? media, bool archived, CancellationToken ct)
    {
        if (qa.HasValue) await SqlHelpers.Require(db, tx, "QuestionsAnswers", qa.Value, ct);
        if (qcm.HasValue) await SqlHelpers.Require(db, tx, "QCMQuestion", qcm.Value, ct);
        if (media.HasValue) await SqlHelpers.Require(db, tx, "Medias", media.Value, ct);

        // Archived definitions retain their foreign keys. They can be archived
        // even if an external editor has invalidated their content; reactivation
        // repeats the full validation.
        if (archived) return;

        if (qcm.HasValue)
        {
            var answers = (await db.QueryAsync<Proposition>(new CommandDefinition("""
                SELECT a.Answer,l.IsTrue FROM QCMQuizz l
                JOIN QCMAnswer a ON a.Id=l.IdQCMAnswer WHERE l.IdQCMQuestion=@qcm;
                """, new { qcm }, tx, cancellationToken: ct))).ToList();

            if (answers.Count is < 2 or > 8 || answers.Any(a => string.IsNullOrWhiteSpace(a.Answer) ||
                (!string.Equals(a.IsTrue, "TRUE", StringComparison.OrdinalIgnoreCase) &&
                 !string.Equals(a.IsTrue, "FALSE", StringComparison.OrdinalIgnoreCase))))
                throw new ApiValidationException("QCM source invalide : 2 à 8 propositions et valeurs booléennes requises.");

            int good = answers.Count(a => string.Equals(a.IsTrue, "TRUE", StringComparison.OrdinalIgnoreCase));
            if (type is ChallengeTypeCodes.QcmSingle or ChallengeTypeCodes.TrueFalse)
            {
                if (good != 1)
                    throw new ApiValidationException("Cette épreuve exige exactement une bonne réponse.");
            }
            else if (type == ChallengeTypeCodes.QcmMultiple)
            {
                if (good < 2)
                    throw new ApiValidationException("Cette épreuve exige au moins deux bonnes réponses.");
            }
            else if (good == 0)
                throw new ApiValidationException("Le QCM source ne contient aucune bonne réponse.");

            if (type == ChallengeTypeCodes.TrueFalse)
            {
                var labels = answers.Select(a => a.Answer.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
                if (answers.Count != 2 || !(labels.SetEquals(new[] { "Vrai", "Faux" }) ||
                    labels.SetEquals(new[] { "True", "False" })))
                    throw new ApiValidationException("Vrai/Faux : le QCM doit contenir exactement Vrai et Faux (ou True et False).");
            }
        }

        if (type == ChallengeTypeCodes.VideoExtract)
        {
            var valid = await db.ExecuteScalarAsync<long>(new CommandDefinition("""
                SELECT COUNT(*) FROM MediaQuizz l
                JOIN Medias m ON m.Id=l.IdMedia JOIN TypeMedia t ON t.Id=m.IdTypeMedia
                WHERE l.IdMedia=@media AND lower(trim(t.Name))='video'
                  AND l.TypeDisplay IN ('BeforeQuestion','DuringQuestion')
                  AND ((@qa IS NOT NULL AND l.IdQuestionAnswer=@qa) OR
                       (@qcm IS NOT NULL AND l.IdQCMQuestion=@qcm));
                """, new { qa, qcm, media }, tx, cancellationToken: ct));
            if (valid == 0)
                throw new ApiValidationException("Le média vidéo doit être associé à la question avant ou pendant son affichage.");
        }
    }

    private static async Task<bool> IsInstalledAsync(SqliteConnection db, IDbTransaction tx, CancellationToken ct)
        => await db.ExecuteScalarAsync<long>(new CommandDefinition(
            "SELECT count(*) FROM sqlite_master WHERE type='table' AND name='Challenges';",
            transaction: tx, cancellationToken: ct)) == 1;

    public static async Task ValidateQuestionDependentsAsync(SqliteConnection db, IDbTransaction tx,
        long id, bool qcm, CancellationToken ct)
    {
        // Keep pre-E fixture databases usable; readiness on the deployed E image
        // separately requires the E schema.
        if (!await IsInstalledAsync(db, tx, ct)) return;
        string field = qcm ? "IdQCMQuestion" : "IdQuestionAnswer";
        var rows = await db.QueryAsync<ReferenceRow>(new CommandDefinition(
            $"SELECT Id,TypeCode,IdQuestionAnswer,IdQCMQuestion,IdMedia FROM Challenges WHERE {field}=@id AND IsArchived=0;",
            new { id }, tx, cancellationToken: ct));
        foreach (var row in rows)
        {
            try
            {
                await ValidateAsync(db, tx, row.TypeCode, row.IdQuestionAnswer,
                    row.IdQCMQuestion, row.IdMedia, false, ct);
            }
            catch (ApiValidationException ex)
            {
                throw new ApiConflictException($"Modification incompatible avec l'épreuve #{row.Id} : {ex.Message}");
            }
        }
    }

    public static async Task EnsureUnusedAsync(SqliteConnection db, IDbTransaction tx,
        long id, bool qcm, CancellationToken ct)
    {
        if (!await IsInstalledAsync(db, tx, ct)) return;
        string field = qcm ? "IdQCMQuestion" : "IdQuestionAnswer";
        var count = await db.ExecuteScalarAsync<long>(new CommandDefinition(
            $"SELECT count(*) FROM Challenges WHERE {field}=@id;",
            new { id }, tx, cancellationToken: ct));
        if (count > 0) throw new ApiConflictException("Cette question est référencée par une épreuve, active ou archivée.");
    }
}
