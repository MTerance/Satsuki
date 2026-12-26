using AkibaQuiz.Contracts;
using AkibaQuiz.Contracts.Models;
using AkibaQuiz.Contracts.Models.Games;
using AkibaQuiz.Contracts.Requests;

namespace AkibaQuiz.Application.Validation;

public static class MultimodeGameValidator
{
    public static void Validate(long? id, SaveMultimodeGameRequest request, string author)
    {
        if (request is null) throw new ApiValidationException("Configuration absente.");
        if (id is <= 0) throw new ApiValidationException("Identifiant de jeu invalide.");
        if (id.HasValue ? request.ExpectedDraftRevision is null or <= 0 : request.ExpectedDraftRevision.HasValue)
            throw new ApiValidationException("Révision attendue requise uniquement pour une modification.");
        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Trim().Length < 2)
            throw new ApiValidationException("Le nom du jeu doit contenir au moins deux caractères.");
        if (string.IsNullOrWhiteSpace(author) || author.Length > 128)
            throw new ApiValidationException("Auteur invalide.");
        var common = request.Common;
        if (common is null || common.MinimumPlayers < 2 || common.MaximumPlayers > 8 ||
            common.MinimumPlayers > common.MaximumPlayers || common.SessionTimeLimitSeconds is <= 0)
            throw new ApiValidationException("Configuration commune invalide (2 à 8 joueurs, durée positive si renseignée).");

        var configurations = (request.Arcade is null ? 0 : 1)
                           + (request.Rush is null ? 0 : 1)
                           + (request.Quest is null ? 0 : 1);
        if (configurations != 1)
            throw new ApiValidationException("Indiquer exactement une configuration de mode.");

        switch (request.ModeTag)
        {
            case GameModeTags.Arcade when request.Arcade is not null:
                ArcadeGameValidator.Validate(new SaveGameRequest { Name = request.Name, Rounds = request.Arcade.Rounds });
                break;
            case GameModeTags.Rush when request.Rush is not null:
                ValidateBoard(request.Rush.Board);
                if (request.Rush.Objective is null)
                    throw new ApiValidationException("Objectif Rush absent.");
                break;
            case GameModeTags.Quest when request.Quest is not null:
                ValidateBoard(request.Quest.Board);
                ValidateQuest(request.Quest.Objective);
                break;
            default:
                throw new ApiValidationException("Mode inconnu ou configuration incompatible.");
        }
    }

    private static void ValidateBoard(BoardConfiguration board)
    {
        if (board is null || board.BoardLayoutVersionId is <= 0 || board.TurnTimeLimitSeconds is <= 0)
            throw new ApiValidationException("Configuration de plateau invalide.");
    }

    private static void ValidateQuest(QuestObjectiveConfiguration objective)
    {
        if (objective is null || objective.Stages is null ||
            (objective.FinishCellId is not null && string.IsNullOrWhiteSpace(objective.FinishCellId)))
            throw new ApiValidationException("Objectif Quest invalide.");
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var stage in objective.Stages)
        {
            if (stage is null || string.IsNullOrWhiteSpace(stage.Id) ||
                stage.Id != stage.Id.Trim() ||
                !Enum.IsDefined(stage.Kind) || !ids.Add(stage.Id))
                throw new ApiValidationException("Étape Quest invalide ou identifiant en double.");
        }
    }

    public static bool IsLegacyCompatible(SaveMultimodeGameRequest request)
        => request.ModeTag == GameModeTags.Arcade &&
           request.Common.MinimumPlayers == 2 &&
           request.Common.MaximumPlayers == 8 &&
           request.Common.SessionTimeLimitSeconds is null;
}
