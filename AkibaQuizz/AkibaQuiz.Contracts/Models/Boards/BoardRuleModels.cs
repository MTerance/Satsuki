using System.Text.Json.Serialization;

namespace AkibaQuiz.Contracts.Models.Boards;

// H stores configuration only, not a session or mutable player state.
// PolicyVersion is interpreted by the future session engine.
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record BoardMovementSettings
{
    public int DiceFaces { get; init; } = 6;
}
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record BoardTurnSettings
{
    public int? RollTimeoutSeconds { get; init; }
    public int? JunctionTimeoutSeconds { get; init; }
    public int? ChallengeTimeoutSeconds { get; init; }
    public int? InterceptionTimeoutSeconds { get; init; }
}
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record BoardInventorySettings
{
    // One compatible variant per code in the pool; inventory capacity is fixed in policy v1.
    public List<MechanicReference> ObjectPool { get; init; } = [];
}
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record BoardChallengeReward
{
    public required long ChallengeId { get; init; }
    public int? Difficulty { get; init; }
    public int MultiplierPercent { get; init; } = 100;
    public int? SpeedBonusPoints { get; init; }
    public int? SpeedBonusWindowSeconds { get; init; }
}
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record BoardEconomySettings
{
    // Proposed editable unit, not an already balanced scoring scale.
    public int PointsPerDifficultyLevel { get; init; } = 100;
    public int? DefaultDifficulty { get; init; }
    public List<BoardChallengeReward> ChallengeRewards { get; init; } = [];
}
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record BoardDuelSettings
{
    // Null means the legacy specific pool. Bank uses the saved gameplay bank.
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? Source { get; init; }
    public int LoserPenaltyPoints { get; init; } = 100;
    public int RewardMultiplierPercent { get; init; } = 100;
    public List<long> ChallengeIds { get; init; } = [];
}
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record BoardRushFinaleSettings
{
    public bool Enabled { get; init; }
    public long? AdvantageThresholdPoints { get; init; }
}
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record BoardQuestProgressSettings
{
    // Entry i is the reward for arrival rank i+1, in points.
    public List<int> ArrivalRewardsByRank { get; init; } = [];
}
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record BoardRuleConfiguration
{
    public BoardMovementSettings Movement { get; init; } = new();
    public BoardTurnSettings Turns { get; init; } = new();
    public BoardInventorySettings Inventory { get; init; } = new();
    public BoardEconomySettings Economy { get; init; } = new();
    public BoardDuelSettings Duels { get; init; } = new();
    // Null for Quest. No duplicate finish cell or token data (F6).
    public BoardRushFinaleSettings? RushFinale { get; init; }
    public BoardQuestProgressSettings? QuestProgress { get; init; }
}
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SaveBoardRulesRequest
{
    public required long ExpectedGameRevision { get; init; }
    public required long ExpectedBoardId { get; init; }
    public required long ExpectedBoardRevision { get; init; }
    public required long ExpectedGameplayRevision { get; init; }
    public required long ExpectedRevision { get; init; }
    public bool ConfirmRebase { get; init; }
    public required BoardRuleConfiguration Configuration { get; init; }
}

// The read-only contract of the confirmed MVP rules. Not deserialized from client input.
public sealed record BoardMovementPolicy(
    bool OvershootAllowed=true,bool BacktrackingDuringMoveAllowed=false,bool EarlyStopAllowed=false,
    bool ExactRollRequired=false,bool ChooseJunction=true,string JunctionTimeoutAction="RandomEligible",
    bool ActivateOnStop=true,bool ActivateExtraMoveDestination=true,int MaxExtraMovesPerTurn=1,
    bool DeadEndsAllowed=false,bool BlockedCellsAllowed=false,bool StartTraversable=true,bool StartInitiallyTriggersDuel=false);
public sealed record BoardTurnPolicy(
    string InitialOrder="Random",string SubsequentOrder="Fixed",string Roll="ManualThenAutomatic",
    int MaxObjectsPerTurn=1,int MaxConsecutiveExtraTurns=1,bool ExtraTurnImmediate=true,
    bool ExtraTurnResetsExtraMoveAllowance=false,bool ObjectUseDuringExtraTurn=false,
    string InactiveParticipation="DuelsAndInterceptions",string ActiveTimeout="Failure",
    bool GmPauseSuspendsCounters=true);
public sealed record BoardInventoryPolicy(int Capacity=4,int StartingRandomObjects=1,
    bool DuplicatesAllowed=false,string DuplicateIdentity="Code",bool SingleUse=true,
    string Sources="BonusAndRewards",string DuplicateDraw="RerollUnowned",string MomoDuplicate="ConvertToPoints");
public sealed record BoardObjectPolicy(
    bool SecondDieBeforeFirstRoll=true,bool SecondDieUsesSameDice=true,bool SecondDieAddsMovement=true,
    int TeleportDestinationChoices=4,bool TeleportIndependentOfExtraMove=true,
    int SwapOpponentChoices=4,bool SwapActivatesBothDestinations=true,bool SwapActiveDestinationFirst=true,
    bool SwapTriggersDuelOnOccupiedArrival=true,int SecondChanceAttempts=1,int SecondChanceRewardPercent=50,
    bool SecondChanceResetsTimer=true,bool InterceptionBeforeSecondChance=true,bool ChangeQuestionBeforeResponse=true,
    bool ChangeQuestionPreservesCategoryDifficultyAndMechanic=true,int ChangeCategoryChoices=4,
    bool ChangeCategoryPreservesDifficulty=true);
public sealed record BoardEconomyPolicy(int StartingPoints=0,int MinimumScore=0,string Scale="LinearDifficulty",
    bool FormatCoefficient=false,int StandardWrongAnswerPenaltyPoints=0,string IndividualRewardRounding="Ceiling",
    string PenaltyRounding="Ceiling",string DuelShareRounding="FloorDiscardRemainder",
    bool ApplyScoreTransactionsChronologically=true,bool SpeedBonusDuringInterception=false,
    bool SpeedBonusDuringSecondChance=false,bool DoubleRewardIncludesSpeedBonus=true);
public sealed record BoardEncounterPolicy(bool OccupiedArrivalTriggersDuel=true,bool IncludeAllOccupants=true,
    bool DuelReplacesCellChallenge=true,string DuelDifficulty="HighestParticipantDifficulty",
    string DuelPool="IndividualRewardTimesRespondingParticipants",bool PenalizeAbsentDuelPlayers=true,
    bool PenalizeAllIfNoWinner=true,bool DuelLosersStay=true,string DuelTie="SharedReward",
    string InterceptionTrigger="AfterActiveFailure",int MaxInterceptionAttempts=1,
    int InterceptionRewardPercent=50,int FailedInterceptionPenaltyPercent=50,bool PenalizeBuzzWithoutAnswer=true);
public sealed record BoardEventPolicy(bool ManualGmPriority=true,bool GmRespectsCooldownAndLimits=true,
    bool QueueEvents=true,bool PersistentEffectsVisible=true,bool FinaleStopsNewEvents=true,
    bool FinaleCancelsPersistentEffects=true,bool RouletteRecursive=false);
public sealed record BoardVictoryPolicy(string Rule,bool RequiresFinish,bool RequiresQuestStages,
    bool SessionTimerHasPriority=true,bool ArrivalCountsOnPassage=false,
    bool EarlyEndByScore=false,bool EndImmediatelyOnFirstArrival=false,string[]? TieBreakOrder=null);
public sealed record BoardRulePolicy(
    int Version,BoardMovementPolicy Movement,BoardTurnPolicy Turns,BoardInventoryPolicy Inventory,
    BoardObjectPolicy Objects,BoardEconomyPolicy Economy,BoardEncounterPolicy Encounters,BoardEventPolicy Events,BoardVictoryPolicy Victory);

public sealed record BoardRuleDraft(long IdGame,long GameRevision,long IdBoard,long BoardRevision,long GameplayRevision,
    long Revision,int SchemaVersion,BoardRuleConfiguration Configuration,string UpdatedAtUtc);
public sealed record BoardRuleObjectChoice(string Code,string Name,string Type,long Revision);
public sealed record BoardRuleEditor(BoardGameplayGame Game,BoardGameplayBoard? Board,long? GameplayRevision,
    int MinimumPlayers,int MaximumPlayers,int? SessionTimeLimitSeconds,int? TurnTimeLimitSeconds,
    BoardRuleDraft? Saved,BoardRuleConfiguration Configuration,BoardRulePolicy Policy,
    IReadOnlyList<BoardRuleObjectChoice> ObjectChoices,IReadOnlyList<BoardGameplayChoice> ChallengeChoices,
    bool NeedsRebase,bool CanSave,IReadOnlyList<string> Issues)
{
    public int GameBankCount { get; init; }
    public bool GameBankAvailable { get; init; }
}
