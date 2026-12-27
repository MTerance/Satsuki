using System.Text.Json.Serialization;
using AkibaQuiz.Contracts.Models.Challenges;

namespace AkibaQuiz.Contracts.Requests;

public sealed class ChallengeSearchQuery
{
    public string? Text { get; set; }
    public string? TypeCode { get; set; }
    public string? ModeTag { get; set; }
    public string Status { get; set; } = "active";
    public bool BaseOnly { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 25;
}

// Explicit write contract. No caller-supplied actor or schema version.
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class SaveChallengeRequest
{
    public string Name { get; set; } = "";
    public string TypeCode { get; set; } = "";
    public long? ExpectedRevision { get; set; }
    public bool IsArchived { get; set; }
    public List<string> ModeTags { get; set; } = [];
    public long? IdQuestionAnswer { get; set; }
    public long? IdQCMQuestion { get; set; }
    public long? IdMedia { get; set; }
    public long? BaseChallengeId { get; set; }
    public EstimationConfiguration? Estimation { get; set; }
    public VideoExtractConfiguration? Video { get; set; }
}
