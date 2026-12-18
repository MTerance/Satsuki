using System.Text.Json.Serialization;

namespace AkibaQuiz.Contracts.Models.Challenges;

public static class ChallengeTypeCodes
{
    public const string QuestionAnswer = "QUESTION_ANSWER";
    public const string QcmSingle = "QCM_SINGLE";
    public const string TrueFalse = "TRUE_FALSE";
    public const string QcmMultiple = "QCM_MULTIPLE";
    public const string Estimation = "ESTIMATION";
    public const string VideoExtract = "VIDEO_EXTRACT";
    public const string Risk = "RISK";
    public const string AllOrNothing = "ALL_OR_NOTHING";

    public static bool IsKnown(string? code) => code is
        QuestionAnswer or QcmSingle or TrueFalse or QcmMultiple or Estimation or VideoExtract or Risk or AllOrNothing;

    public static bool IsMechanic(string? code) => code is Risk or AllOrNothing;
}

public sealed record ChallengeTypeModel(string Code, string Name, string Family, IReadOnlyList<string> AllowedModeTags);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class EstimationConfiguration
{
    public string Prompt { get; set; } = "";
    public decimal? ExpectedValue { get; set; }
    public decimal? Tolerance { get; set; }
    public string? Unit { get; set; }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class VideoExtractConfiguration
{
    public decimal? StartSeconds { get; set; }
    public decimal? EndSeconds { get; set; }
}

public sealed record ChallengeSummary(
    long Id, string Name, string TypeCode, long Revision, bool IsArchived, IReadOnlyList<string> ModeTags);

public sealed class ChallengeDraft
{
    public required ChallengeSummary Challenge { get; init; }
    public int ConfigurationSchemaVersion { get; init; }
    public long? IdQuestionAnswer { get; init; }
    public long? IdQCMQuestion { get; init; }
    public long? IdMedia { get; init; }
    public long? BaseChallengeId { get; init; }
    public EstimationConfiguration? Estimation { get; init; }
    public VideoExtractConfiguration? Video { get; init; }
    public required string Author { get; init; }
    public required string CreatedAtUtc { get; init; }
    public required string UpdatedAtUtc { get; init; }
}

public sealed record ChallengePage(
    IReadOnlyList<ChallengeSummary> Items, long TotalCount, int Page, int PageSize)
{
    public long TotalPages => (TotalCount + PageSize - 1) / PageSize;
}
