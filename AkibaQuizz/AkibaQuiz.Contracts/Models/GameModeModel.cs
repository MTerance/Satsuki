namespace AkibaQuiz.Contracts.Models;

public static class GameModeTags
{
    public const string Arcade = "ARCADE";
    public const string Rush = "AKIBA_RUSH";
    public const string Quest = "AKIBA_QUEST";
}

public sealed class GameModeModel
{
    public long Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Tag { get; set; } = string.Empty;
}

// Contrat HTTP dédié. Les anciens DTO Game restent inchangés.
public sealed record GameModeDto(long Id, string Name, string Tag);
