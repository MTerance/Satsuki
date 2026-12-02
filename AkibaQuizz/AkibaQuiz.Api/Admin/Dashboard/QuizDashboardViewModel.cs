
using System;
using System.Collections.Generic;
using System.Linq;
using AkibaQuiz.Application.Auditing;
using AkibaQuiz.Contracts.Models.Dashboard;

namespace AkibaQuiz.Api.Admin.Dashboard;

public sealed class QuizDashboardViewModel
{
    public QuizDashboardSnapshot Snapshot { get; init; }
        = new();

    public AuditPage? RecentAudit { get; init; }

    public bool CanManageQuestions { get; init; }

    public bool CanManageGames { get; init; }

    public bool CanManageReferences { get; init; }

    public bool CanViewAudit { get; init; }

    public bool CanDeleteContent { get; init; }


    public QuizDashboardStatistics Statistics =>
        Snapshot.Statistics;

    public QuizDashboardQualityStatistics Quality =>
        Snapshot.Quality;

    public IReadOnlyList<QuizDashboardCategoryStatistics>
        Categories => Snapshot.Categories;

    public DateTimeOffset GeneratedAtUtc =>
        Snapshot.GeneratedAtUtc;

    public long CategorizedQuestionCount =>
        Categories.Sum(c => c.TotalQuestionCount);

    public long UncategorizedQuestionCount =>
        Statistics.TotalQuestionCount
        - CategorizedQuestionCount;

    public bool HasCategoryIntegrityIssue =>
        UncategorizedQuestionCount != 0;

    public bool HasCriticalQualityIssues =>
        Quality.QcmWithoutCorrectAnswer > 0
        || Quality.QcmWithoutAnswers > 0;
}
