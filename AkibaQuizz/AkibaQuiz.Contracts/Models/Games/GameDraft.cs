using AkibaQuiz.Contracts.Models;

namespace AkibaQuiz.Contracts.Models.Games;

// GameId is the durable identity. DraftRevision is not a published version.
public sealed record GameDefinition(
    long Id, string Name, string Author, string? CreationDate,
    long IdGameMode, string ModeTag, long DraftRevision, bool IsArchived);

public sealed class CommonGameConfiguration
{
    public int MinimumPlayers { get; set; } = 2;
    public int MaximumPlayers { get; set; } = 8;
    // A missing value is permitted during editing. Publication rules come later.
    public int? SessionTimeLimitSeconds { get; set; }
}

public sealed class ArcadeConfiguration
{
    // Relational projection of GameRounds/RoundQuestions, never duplicated in JSON.
    public List<GameRoundModel> Rounds { get; init; } = [];
}

public sealed class BoardConfiguration
{
    // A reference to a future immutable version, not a local Stage Studio path.
    public long? BoardLayoutVersionId { get; set; }
    public int? TurnTimeLimitSeconds { get; set; }
}

public sealed class RushObjectiveConfiguration
{
    // Fixed rule, not a setting. Session duration belongs to Common.
    public const string Rule = "HighestScoreAtTimeLimit";
}

public sealed class RushConfiguration
{
    public BoardConfiguration Board { get; set; } = new();
    public RushObjectiveConfiguration Objective { get; set; } = new();
}

public enum QuestStageKind
{
    Collect = 1,
    Unlock = 2
}

public sealed class QuestStageConfiguration
{
    // Stable stage identifier inside the draft; geometry bindings come later.
    public string Id { get; set; } = string.Empty;
    public QuestStageKind Kind { get; set; }
    public string? Label { get; set; }
}

public sealed class QuestObjectiveConfiguration
{
    public string? FinishCellId { get; set; }
    public List<QuestStageConfiguration> Stages { get; set; } = [];
}

public sealed class QuestConfiguration
{
    public BoardConfiguration Board { get; set; } = new();
    public QuestObjectiveConfiguration Objective { get; set; } = new();
}

public sealed class GameDraft
{
    public required GameDefinition Game { get; init; }
    public required CommonGameConfiguration Common { get; init; }
    public int ConfigurationSchemaVersion { get; init; }
    public bool LegacyCompatible { get; init; }
    // Exactly one mode-specific configuration is present.
    public ArcadeConfiguration? Arcade { get; init; }
    public RushConfiguration? Rush { get; init; }
    public QuestConfiguration? Quest { get; init; }
}
