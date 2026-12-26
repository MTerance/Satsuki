using System.Text.Json.Serialization;

namespace AkibaQuiz.Contracts.Dtos.Games;

// Wire contracts are separate from SQLite entities and application models.
// Read contracts expose immutable identity and the current draft revision.
public sealed record GameDefinitionDto(
    long Id, string Name, string Author, string? CreationDate,
    long IdGameMode, string ModeTag, long DraftRevision, bool IsArchived);

public sealed record CommonConfigurationDto(
    int MinimumPlayers, int MaximumPlayers, int? SessionTimeLimitSeconds);

public sealed record ArcadeRoundQuestionDto(
    long Id, long Position, long? IdQuestionAnswer,
    long? IdQCMQuestion, long? IdListQuestionsAnswers);

public sealed record ArcadeRoundDto(
    long Id, int Position, IReadOnlyList<ArcadeRoundQuestionDto> Questions);

public sealed record ArcadeConfigurationDto(IReadOnlyList<ArcadeRoundDto> Rounds);
public sealed record BoardConfigurationDto(long? BoardLayoutVersionId, int? TurnTimeLimitSeconds);
public sealed record RushObjectiveDto(string Rule);
public sealed record RushConfigurationDto(BoardConfigurationDto Board, RushObjectiveDto Objective);
public sealed record QuestStageDto(string Id, string Kind, string? Label);
public sealed record QuestObjectiveDto(string? FinishCellId, IReadOnlyList<QuestStageDto> Stages);
public sealed record QuestConfigurationDto(BoardConfigurationDto Board, QuestObjectiveDto Objective);

public sealed record GameDraftDto(
    GameDefinitionDto Game,
    CommonConfigurationDto Common,
    int ConfigurationSchemaVersion,
    bool LegacyCompatible,
    ArcadeConfigurationDto? Arcade,
    RushConfigurationDto? Rush,
    QuestConfigurationDto? Quest);

// Strict write contracts: do not bind read-only IDs, author, archived state, schema or compatibility.
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class SaveGameDraftDto
{
    public string? Name { get; set; }
    public string? ModeTag { get; set; }
    public long? ExpectedDraftRevision { get; set; }
    public CommonConfigurationWriteDto? Common { get; set; }
    public ArcadeConfigurationWriteDto? Arcade { get; set; }
    public RushConfigurationWriteDto? Rush { get; set; }
    public QuestConfigurationWriteDto? Quest { get; set; }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class CommonConfigurationWriteDto
{
    public int MinimumPlayers { get; set; } = 2;
    public int MaximumPlayers { get; set; } = 8;
    public int? SessionTimeLimitSeconds { get; set; }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class ArcadeConfigurationWriteDto
{
    public List<ArcadeRoundWriteDto?>? Rounds { get; set; }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class ArcadeRoundWriteDto
{
    public long Position { get; set; }
    public List<ArcadeRoundQuestionWriteDto?>? Questions { get; set; }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class ArcadeRoundQuestionWriteDto
{
    public long Position { get; set; }
    public long? IdQuestionAnswer { get; set; }
    public long? IdQCMQuestion { get; set; }
    // Reserved legacy field, non-null remains prohibited by the application validator.
    public long? IdListQuestionsAnswers { get; set; }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class BoardConfigurationWriteDto
{
    public long? BoardLayoutVersionId { get; set; }
    public int? TurnTimeLimitSeconds { get; set; }
}

// Rush's objective is fixed; a client sends an empty objective object.
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class RushObjectiveWriteDto { }

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class RushConfigurationWriteDto
{
    public BoardConfigurationWriteDto? Board { get; set; }
    public RushObjectiveWriteDto? Objective { get; set; }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class QuestStageWriteDto
{
    public string? Id { get; set; }
    public string? Kind { get; set; }
    public string? Label { get; set; }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class QuestObjectiveWriteDto
{
    public string? FinishCellId { get; set; }
    public List<QuestStageWriteDto?>? Stages { get; set; }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class QuestConfigurationWriteDto
{
    public BoardConfigurationWriteDto? Board { get; set; }
    public QuestObjectiveWriteDto? Objective { get; set; }
}
