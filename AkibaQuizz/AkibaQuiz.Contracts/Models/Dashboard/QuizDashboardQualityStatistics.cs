namespace AkibaQuiz.Contracts.Models.Dashboard;

public sealed class QuizDashboardQualityStatistics
{
    public long QuestionAnswersWithoutTags { get; init; }

    public long QcmWithoutTags { get; init; }

    public long UnusedQuestionAnswers { get; init; }

    public long UnusedQcm { get; init; }

    public long QuestionAnswersWithoutMedia { get; init; }

    public long QcmWithoutMedia { get; init; }

    public long QcmWithoutCorrectAnswer { get; init; }

    public long QcmWithoutAnswers { get; init; }

    public long QcmWithSingleAnswer { get; init; }

    public long UnusedCategories { get; init; }

    public long UnusedTags { get; init; }

    public long QuestionsWithoutTags =>
        QuestionAnswersWithoutTags + QcmWithoutTags;

    public long UnusedQuestions =>
        UnusedQuestionAnswers + UnusedQcm;

    public long QuestionsWithoutMedia =>
        QuestionAnswersWithoutMedia + QcmWithoutMedia;
}
