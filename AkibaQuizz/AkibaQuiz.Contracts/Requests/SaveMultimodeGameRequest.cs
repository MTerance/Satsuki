using AkibaQuiz.Contracts.Models.Games;

namespace AkibaQuiz.Contracts.Requests;

public sealed class SaveArcadeConfiguration
{
    public List<SaveGameRoundRequest> Rounds { get; set; } = [];
}

public sealed class SaveMultimodeGameRequest
{
    public string Name { get; set; } = string.Empty;
    public string ModeTag { get; set; } = string.Empty;
    // Null on creation; required and positive on update.
    public long? ExpectedDraftRevision { get; set; }
    public CommonGameConfiguration Common { get; set; } = new();
    public SaveArcadeConfiguration? Arcade { get; set; }
    public RushConfiguration? Rush { get; set; }
    public QuestConfiguration? Quest { get; set; }
}
