using AkibaQuiz.Contracts.Models;
using AkibaQuiz.Contracts.Models.Games;

namespace AkibaQuiz.Api.Admin.GameCatalog;

public sealed class GameCatalogIndexVm
{
    public IReadOnlyList<GameDefinition> Games { get; init; } = [];
    public string? ModeTag { get; init; }
    public string Status { get; init; } = "active";
    public bool CanManageGames { get; init; }

    public static string ModeName(string tag) => tag switch
    {
        GameModeTags.Arcade => "Arcade",
        GameModeTags.Rush => "Akiba Rush",
        GameModeTags.Quest => "Akiba Quest",
        _ => tag
    };

    public static bool IsKnownMode(string? mode) =>
        mode is GameModeTags.Arcade or GameModeTags.Rush or GameModeTags.Quest;
}
