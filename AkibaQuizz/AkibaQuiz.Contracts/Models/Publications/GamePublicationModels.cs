using AkibaQuiz.Contracts.Models.Boards;
using AkibaQuiz.Contracts.Models.Challenges;
using AkibaQuiz.Contracts.Models.Games;
using AkibaQuiz.Contracts.Models.Stages;
using System.Text.Json.Serialization;

namespace AkibaQuiz.Contracts.Models.Publications;

public sealed record PublicationIssue(string Severity,string Section,string Code,string Message)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? CellId { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public int? ActualCount { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public int? RequiredCount { get; init; }
}
public sealed record PublishedGameInfo(long GameId,long Version,string Name,string ModeTag,long GameRevision,
    string SnapshotSha256,string PublishedAtUtc,int AssetCount,long AssetBytes);
public sealed record PublishedGamePage(IReadOnlyList<PublishedGameInfo> Items,long TotalCount,int Page,int PageSize);
public sealed record PublicationStatistics(int QuestionCount,int ChallengeCount,int CellCount,int AssetCount,long AssetBytes);
public sealed record GamePublicationReport(long GameId,string Name,string ModeTag,long GameRevision,
    IReadOnlyList<PublicationIssue> Issues,PublicationStatistics Statistics,string? Fingerprint,PublishedGameInfo? Latest)
{
    public bool CanPublish=>Fingerprint is not null&&Issues.All(x=>x.Severity!="Error");
    public bool IsAlreadyPublished=>CanPublish&&Latest?.SnapshotSha256==Fingerprint;
}
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class PublishGameRequest
{
    // Full candidate checksum: includes all referenced content and media, not just game revision.
    public required string ExpectedFingerprint { get; init; }
}
public sealed record PublishGameResult(bool Created,PublishedGameInfo Publication);
public sealed record PublicationGame(long Id,string Name,string ModeTag,long DraftRevision);
public sealed record PublicationCategory(long Id,string Name);
public sealed record PublicationTag(long Id,string Name,string? Color);
public sealed record PublicationAnswer(long Id,long IdQCMAnswer,string Answer,bool IsTrue);
public sealed record PublicationMediaAssociation(long Id,long IdMedia,string TypeDisplay,string AssetKey);
public sealed record PublicationQuestion(string Kind,long Id,string Question,string? Answer,long IdCategory,
    IReadOnlyList<PublicationAnswer> Answers,IReadOnlyList<PublicationTag> Tags,IReadOnlyList<PublicationMediaAssociation> Medias);
public sealed record PublicationChallenge(long Id,string Name,string TypeCode,long Revision,IReadOnlyList<string> ModeTags,
    long? IdQuestionAnswer,long? IdQCMQuestion,long? IdMedia,long? BaseChallengeId,
    EstimationConfiguration? Estimation,VideoExtractConfiguration? Video);
public sealed record PublicationAsset(string Key,long? IdMedia,string Name,string MediaType,string MimeType,
    string Sha256,long SizeBytes);
public sealed record PublicationBoard(BoardLayoutDraft Layout,StageManifest Stage,StageGeometryManifest Geometry,
    BoardGameplayDraft Gameplay,BoardRuleDraft Rules,BoardRulePolicy Policy,string MapAssetKey,string? FinishCellId,
    IReadOnlyList<BoardMechanicDefinition> Mechanics);

// Entire reproducible configuration, without live catalogue URLs or secrets.
// Version/publishedAt are in PublishedGameInfo outside this hashed payload.
public sealed record GamePublicationSnapshot(int SchemaVersion,PublicationGame Game,CommonGameConfiguration Common,
    ArcadeConfiguration? Arcade,RushConfiguration? Rush,QuestConfiguration? Quest,PublicationBoard? Board,
    IReadOnlyList<PublicationChallenge> Challenges,IReadOnlyList<PublicationQuestion> Questions,
    IReadOnlyList<PublicationCategory> Categories,IReadOnlyList<PublicationAsset> Assets);
public sealed record PublishedSnapshotFile(PublishedGameInfo Info,byte[] Bytes);
public sealed record PublishedAssetFile(string Key,string Sha256,byte[] Bytes);
