namespace AkibaQuiz.Contracts.Models.Dashboard
{
    public sealed class QuizDashboardCategoryStatistics
    {
        public long CategoryId { get; init; }

        public string CategoryName { get; init; } = string.Empty;

        public long QuestionAnswerCount { get; init; }

        public long QcmCount { get; init; }

        public long TotalQuestionCount =>
            QuestionAnswerCount + QcmCount;
    }
}