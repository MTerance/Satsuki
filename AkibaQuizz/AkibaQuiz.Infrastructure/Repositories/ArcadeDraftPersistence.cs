using AkibaQuiz.Contracts.Requests;
using AkibaQuiz.Infrastructure;
using Dapper;
using Microsoft.Data.Sqlite;
using System.Data;

namespace AkibaQuiz.Infrastructure.Repositories;

internal static class ArcadeDraftPersistence
{
    internal static async Task ValidateQuestions(SqliteConnection db, System.Data.IDbTransaction tx,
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

    internal static async Task ReplaceRoundsAsync(SqliteConnection db, IDbTransaction tx, long key,
        SaveGameRequest value, CancellationToken ct)
    {
        await db.ExecuteAsync(new CommandDefinition(
            "DELETE FROM RoundQuestions WHERE IdGameRound IN(SELECT Id FROM GameRounds WHERE IdGame=@key); " +
            "DELETE FROM GameRounds WHERE IdGame=@key", new { key }, tx, cancellationToken: ct));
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
    }
}
