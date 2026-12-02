namespace AkibaQuiz.Contracts.Models.Dashboard
{
    public sealed class QuizDashboardStatistics
    {
        public long QuestionAnswerCount { get; init; }

        public long QcmCount { get; init; }

        public long GameCount { get; init; }

        public long RoundCount { get; init; }

        public long CategoryCount { get; init; }

        public long TagCount { get; init; }

        public long MediaCount { get; init; }

        public long MediaAssociationCount { get; init; }

        public long TotalQuestionCount =>
            QuestionAnswerCount + QcmCount;
    }
}