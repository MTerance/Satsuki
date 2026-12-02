using System.Collections.Generic;
using AkibaQuiz.Contracts.Models;

namespace AkibaQuiz.Api.Admin.GameCatalog
{
    public sealed class GameCatalogIndexVm
    {
        public IReadOnlyList<GameSummaryModel>
            Games
        { get; init; } = [];

        public bool CanManageGames { get; init; }
    }
}