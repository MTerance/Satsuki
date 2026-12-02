
using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AkibaQuiz.Application.Interfaces.Dashboard;
using AkibaQuiz.Contracts.Models.Dashboard;
using AkibaQuiz.Infrastructure.Database;
using Dapper;
using Microsoft.Extensions.Logging;

namespace AkibaQuiz.Infrastructure.Repositories.Dashboard;

public sealed class QuizDashboardRepository(
    SqliteConnectionFactory factory,
    ILogger<QuizDashboardRepository> logger)
    : IQuizDashboardRepository
{
    // ==========================================
    // 1. STATISTIQUES GENERALES
    // ==========================================

    private const string StatisticsSql = """
        SELECT
            (SELECT COUNT(*) FROM QuestionsAnswers)
                AS QuestionAnswerCount,

            (SELECT COUNT(*) FROM QCMQuestion)
                AS QcmCount,

            (SELECT COUNT(*) FROM Games)
                AS GameCount,

            (SELECT COUNT(*) FROM GameRounds)
                AS RoundCount,

            (SELECT COUNT(*) FROM Categories)
                AS CategoryCount,

            (SELECT COUNT(*) FROM Tags)
                AS TagCount,

            (SELECT COUNT(*) FROM Medias)
                AS MediaCount,

            (SELECT COUNT(*) FROM MediaQuizz)
                AS MediaAssociationCount;
        """;

    // ==========================================
    // 2. STATISTIQUES PAR CATEGORIE
    // ==========================================

    private const string CategoriesSql = """
        WITH QuestionAnswerStatistics AS
        (
            SELECT
                IdCategory,
                COUNT(*) AS Total
            FROM QuestionsAnswers
            GROUP BY IdCategory
        ),
        QcmStatistics AS
        (
            SELECT
                IdCategory,
                COUNT(*) AS Total
            FROM QCMQuestion
            GROUP BY IdCategory
        )
        SELECT
            c.Id AS CategoryId,
            c.Name AS CategoryName,

            COALESCE(qa.Total, 0)
                AS QuestionAnswerCount,

            COALESCE(qcm.Total, 0)
                AS QcmCount

        FROM Categories c

        LEFT JOIN QuestionAnswerStatistics qa
            ON qa.IdCategory = c.Id

        LEFT JOIN QcmStatistics qcm
            ON qcm.IdCategory = c.Id

        ORDER BY
            COALESCE(qa.Total, 0)
                + COALESCE(qcm.Total, 0) DESC,
            c.Name COLLATE NOCASE ASC,
            c.Id ASC;
        """;

    // ==========================================
    // 3. QUALITE EDITORIALE
    // ==========================================

    private const string QualitySql = """
        WITH QcmAnswerStatistics AS
        (
            SELECT
                qq.IdQCMQuestion,

                COUNT(DISTINCT qq.IdQCMAnswer)
                    AS AnswerCount,

                COUNT(DISTINCT CASE
                    WHEN UPPER(
                        TRIM(CAST(qq.IsTrue AS TEXT))
                    ) IN ('TRUE', '1')
                    THEN qq.IdQCMAnswer
                END) AS CorrectAnswerCount

            FROM QCMQuizz qq

            INNER JOIN QCMAnswer a
                ON a.Id = qq.IdQCMAnswer

            GROUP BY qq.IdQCMQuestion
        )

        SELECT

            -- Questions / Reponses sans tag

            (
                SELECT COUNT(*)
                FROM QuestionsAnswers qa
                WHERE qa.Id NOT IN
                (
                    SELECT tq.IdQuestionAnswer
                    FROM TagQuizz tq
                    INNER JOIN Tags t
                        ON t.Id = tq.IdTag
                    WHERE tq.IdQuestionAnswer IS NOT NULL
                      AND tq.IdQCM IS NULL
                )
            ) AS QuestionAnswersWithoutTags,

            -- QCM sans tag

            (
                SELECT COUNT(*)
                FROM QCMQuestion qcm
                WHERE qcm.Id NOT IN
                (
                    SELECT tq.IdQCM
                    FROM TagQuizz tq
                    INNER JOIN Tags t
                        ON t.Id = tq.IdTag
                    WHERE tq.IdQCM IS NOT NULL
                      AND tq.IdQuestionAnswer IS NULL
                )
            ) AS QcmWithoutTags,

            -- Questions / Reponses inutilisees

            (
                SELECT COUNT(*)
                FROM QuestionsAnswers qa
                WHERE qa.Id NOT IN
                (
                    SELECT rq.IdQuestionAnswer
                    FROM RoundQuestions rq

                    INNER JOIN GameRounds gr
                        ON gr.Id = rq.IdGameRound

                    INNER JOIN Games g
                        ON g.Id = gr.IdGame

                    WHERE rq.IdQuestionAnswer IS NOT NULL
                      AND rq.IdQCMQuestion IS NULL
                      AND rq.IdListQuestionsAnswers IS NULL
                )
            ) AS UnusedQuestionAnswers,

            -- QCM inutilises

            (
                SELECT COUNT(*)
                FROM QCMQuestion qcm
                WHERE qcm.Id NOT IN
                (
                    SELECT rq.IdQCMQuestion
                    FROM RoundQuestions rq

                    INNER JOIN GameRounds gr
                        ON gr.Id = rq.IdGameRound

                    INNER JOIN Games g
                        ON g.Id = gr.IdGame

                    WHERE rq.IdQCMQuestion IS NOT NULL
                      AND rq.IdQuestionAnswer IS NULL
                      AND rq.IdListQuestionsAnswers IS NULL
                )
            ) AS UnusedQcm,

            -- Questions / Reponses sans media

            (
                SELECT COUNT(*)
                FROM QuestionsAnswers qa
                WHERE qa.Id NOT IN
                (
                    SELECT mq.IdQuestionAnswer
                    FROM MediaQuizz mq

                    INNER JOIN Medias m
                        ON m.Id = mq.IdMedia

                    WHERE mq.IdQuestionAnswer IS NOT NULL
                      AND mq.IdQCMQuestion IS NULL
                )
            ) AS QuestionAnswersWithoutMedia,

            -- QCM sans media

            (
                SELECT COUNT(*)
                FROM QCMQuestion qcm
                WHERE qcm.Id NOT IN
                (
                    SELECT mq.IdQCMQuestion
                    FROM MediaQuizz mq

                    INNER JOIN Medias m
                        ON m.Id = mq.IdMedia

                    WHERE mq.IdQCMQuestion IS NOT NULL
                      AND mq.IdQuestionAnswer IS NULL
                )
            ) AS QcmWithoutMedia,

            -- QCM sans reponse correcte

            (
                SELECT COUNT(*)
                FROM QCMQuestion qcm

                LEFT JOIN QcmAnswerStatistics a
                    ON a.IdQCMQuestion = qcm.Id

                WHERE COALESCE(
                    a.CorrectAnswerCount, 0
                ) = 0
            ) AS QcmWithoutCorrectAnswer,

            -- QCM sans proposition

            (
                SELECT COUNT(*)
                FROM QCMQuestion qcm

                LEFT JOIN QcmAnswerStatistics a
                    ON a.IdQCMQuestion = qcm.Id

                WHERE COALESCE(a.AnswerCount, 0) = 0
            ) AS QcmWithoutAnswers,

            -- QCM avec une seule proposition

            (
                SELECT COUNT(*)
                FROM QCMQuestion qcm

                LEFT JOIN QcmAnswerStatistics a
                    ON a.IdQCMQuestion = qcm.Id

                WHERE COALESCE(a.AnswerCount, 0) = 1
            ) AS QcmWithSingleAnswer,

            -- Categories inutilisees

            (
                SELECT COUNT(*)
                FROM Categories c

                WHERE c.Id NOT IN
                (
                    SELECT IdCategory
                    FROM QuestionsAnswers
                    WHERE IdCategory IS NOT NULL
                )

                AND c.Id NOT IN
                (
                    SELECT IdCategory
                    FROM QCMQuestion
                    WHERE IdCategory IS NOT NULL
                )
            ) AS UnusedCategories,

            -- Tags inutilises

            (
                SELECT COUNT(*)
                FROM Tags t

                WHERE t.Id NOT IN
                (
                    SELECT tq.IdTag
                    FROM TagQuizz tq

                    INNER JOIN QuestionsAnswers qa
                        ON qa.Id = tq.IdQuestionAnswer

                    WHERE tq.IdTag IS NOT NULL
                      AND tq.IdQCM IS NULL

                    UNION

                    SELECT tq.IdTag
                    FROM TagQuizz tq

                    INNER JOIN QCMQuestion qcm
                        ON qcm.Id = tq.IdQCM

                    WHERE tq.IdTag IS NOT NULL
                      AND tq.IdQuestionAnswer IS NULL
                )
            ) AS UnusedTags;
        """;

    // ==========================================
    // 4. CONSTRUCTION DU SNAPSHOT
    // ==========================================

    public async Task<QuizDashboardSnapshot>
        GetSnapshotAsync(
            CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var totalWatch = Stopwatch.StartNew();

        // Connexion strictement en lecture seule.

        await using var db =
            await factory.OpenReadOnlyAsync(
                cancellationToken);

        var connectionMs =
            totalWatch.Elapsed.TotalMilliseconds;

        using var transaction =
            db.BeginTransaction(deferred: true);

        var watch = Stopwatch.StartNew();

        // --------------------------------------
        // Statistiques generales
        // --------------------------------------

        var statistics =
            await db.QuerySingleAsync
                <QuizDashboardStatistics>(
                    new CommandDefinition(
                        StatisticsSql,
                        transaction: transaction,
                        cancellationToken: cancellationToken));

        var statisticsMs =
            watch.Elapsed.TotalMilliseconds;

        cancellationToken.ThrowIfCancellationRequested();

        // --------------------------------------
        // Repartition par categorie
        // --------------------------------------

        watch.Restart();

        var categories =
            (await db.QueryAsync
                <QuizDashboardCategoryStatistics>(
                    new CommandDefinition(
                        CategoriesSql,
                        transaction: transaction,
                        cancellationToken: cancellationToken)))
            .ToList();

        var categoriesMs =
            watch.Elapsed.TotalMilliseconds;

        cancellationToken.ThrowIfCancellationRequested();

        // --------------------------------------
        // Qualite editoriale
        // --------------------------------------

        watch.Restart();

        var quality =
            await db.QuerySingleAsync
                <QuizDashboardQualityStatistics>(
                    new CommandDefinition(
                        QualitySql,
                        transaction: transaction,
                        cancellationToken: cancellationToken));

        var qualityMs =
            watch.Elapsed.TotalMilliseconds;

        cancellationToken.ThrowIfCancellationRequested();

        // Fin de la transaction de lecture.

        transaction.Commit();

        totalWatch.Stop();

        // --------------------------------------
        // Controle de coherence des categories
        // --------------------------------------

        long categorizedQuestions =
            categories.Sum(
                category => category.TotalQuestionCount);

        if (categorizedQuestions
            != statistics.TotalQuestionCount)
        {
            logger.LogWarning(
                "DASHBOARD INTEGRITY " +
                "TotalQuestions={TotalQuestions} " +
                "CategorizedQuestions={CategorizedQuestions}",
                statistics.TotalQuestionCount,
                categorizedQuestions);
        }

        // --------------------------------------
        // Journalisation des performances
        // --------------------------------------

        logger.LogInformation(
            "DASHBOARD PERF " +
            "QA={QuestionAnswerCount} " +
            "QCM={QcmCount} " +
            "Games={GameCount} " +
            "ConnectionMs={ConnectionMs:F2} " +
            "StatisticsMs={StatisticsMs:F2} " +
            "CategoriesMs={CategoriesMs:F2} " +
            "QualityMs={QualityMs:F2} " +
            "TotalMs={TotalMs:F2}",

            statistics.QuestionAnswerCount,
            statistics.QcmCount,
            statistics.GameCount,
            connectionMs,
            statisticsMs,
            categoriesMs,
            qualityMs,
            totalWatch.Elapsed.TotalMilliseconds);

        return new QuizDashboardSnapshot
        {
            GeneratedAtUtc = DateTimeOffset.UtcNow,

            Statistics = statistics,

            Categories = categories,

            Quality = quality
        };
    }
}
