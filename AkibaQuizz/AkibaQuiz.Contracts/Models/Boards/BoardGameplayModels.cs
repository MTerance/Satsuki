using System.Text.Json.Serialization;

namespace AkibaQuiz.Contracts.Models.Boards;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record BoardCellGameplay
{
    public required string CellId { get; init; }
    public string Kind { get; init; } = "Neutral";
    public List<long> ChallengeIds { get; init; } = [];
    // One challenge per activation, in this order; counter belongs to the runtime.
    public string Exhaustion { get; init; } = "Neutral";
    public int? MaxActivations { get; init; }
    public BoardCellEffect? Effect { get; init; }
}
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record BoardCellEffect
{
    public required string Code { get; init; }
    public int? Amount { get; init; }
    public long? CategoryId { get; init; }
    public string? EventCode { get; init; }
    public MechanicReference? Catalog { get; init; }
}
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record QuestStageBinding
{
    public required string StageId { get; init; }
    public required string CellId { get; init; }
    public required string TokenCode { get; init; }
}
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record BoardGameplayConfiguration
{
    public List<BoardCellGameplay> Cells { get; init; } = [];
    public List<QuestStageBinding> QuestBindings { get; init; } = [];
    public List<MechanicReference> EnabledEvents { get; init; } = [];
}
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SaveBoardGameplayRequest
{
    public required long IdBoard { get; init; }
    public required long ExpectedBoardRevision { get; init; }
    public required long ExpectedGameRevision { get; init; }
    // Zero = not yet created.
    public required long ExpectedRevision { get; init; }
    public bool ConfirmRebase { get; init; }
    public required BoardGameplayConfiguration Configuration { get; init; }
}
public sealed record BoardGameplayGame(long Id,string Name,string ModeTag,long DraftRevision,bool IsArchived);
public sealed record BoardGameplayBoard(long Id,string Name,long Revision);
public sealed record BoardGameplayCell(string CellId,string Label,string Role,string SurfaceId);
public sealed record BoardGameplayQuestStage(string Id,string Kind,string? Label);
public sealed record BoardGameplayDraft(long IdGame,long IdBoard,long BoardRevision,long GameRevision,
    long Revision,BoardGameplayConfiguration Configuration,string UpdatedAtUtc);
public sealed record BoardGameplayEditor(BoardGameplayGame Game,BoardGameplayBoard? Board,
    IReadOnlyList<BoardGameplayCell> Cells,IReadOnlyList<BoardGameplayQuestStage> QuestStages,
    BoardGameplayDraft? Saved,bool NeedsRebase,IReadOnlyList<string> Issues)
{
    public IReadOnlyList<BoardGameplayMechanicChoice> Mechanics { get; init; } = [];
    // Only Quest interprets the physical Finish role as an arrival.
    public string? FinishCellId => Game.ModeTag=="AKIBA_QUEST" && Cells.Count(c=>c.Role=="Finish")==1
        ? Cells.Single(c=>c.Role=="Finish").CellId : null;
}
public sealed record BoardGameplayMechanicChoice(string Code,string Name,string Kind,long Revision,bool CellAllowed,bool GlobalAllowed);
public sealed record BoardGameplayChoice(long Id,string Name);
public sealed record BoardGameplayChoices(IReadOnlyList<BoardGameplayChoice> Items,long TotalCount,int Page,int PageSize);

