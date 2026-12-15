namespace AkibaQuiz.Contracts.Models.References;

public sealed class TagUsageModel
{
    public long Id { get; set; }

    public string Name { get; set; }
        = string.Empty;

    public string? Color { get; set; }

    public long QuestionAnswerCount { get; set; }

    public long QcmCount { get; set; }

    public long AssociationCount { get; set; }

    public long TotalQuestionCount =>
        QuestionAnswerCount + QcmCount;

    public bool IsUsed =>
        AssociationCount > 0;
}