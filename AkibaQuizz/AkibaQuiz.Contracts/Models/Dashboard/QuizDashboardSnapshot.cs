namespace AkibaQuiz.Contracts.Models.Dashboard;

public sealed class QuizDashboardSnapshot
{
    public DateTimeOffset GeneratedAtUtc { get; init; }

    public QuizDashboardStatistics Statistics { get; init; }
        = new();

    public QuizDashboardQualityStatistics Quality { get; init; }
        = new();

    public IReadOnlyList<QuizDashboardCategoryStatistics>
        Categories
    { get; init; }
        = Array.Empty<QuizDashboardCategoryStatistics>();
}
