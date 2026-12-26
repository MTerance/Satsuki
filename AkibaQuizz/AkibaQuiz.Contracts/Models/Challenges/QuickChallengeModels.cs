using System.Text.Json.Serialization;
namespace AkibaQuiz.Contracts.Models.Challenges;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record QuickQuestionReference(string Kind,long Id);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record QuickChallengeRequest
{
    public List<QuickQuestionReference> Questions { get; init; } = [];
}
public sealed record QuickChallengeResult(long Id,string Name,string TypeCode,long? IdQuestionAnswer,long? IdQCMQuestion,bool Created);
