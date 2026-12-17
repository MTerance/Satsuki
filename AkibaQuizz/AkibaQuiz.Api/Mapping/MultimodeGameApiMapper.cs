using AkibaQuiz.Contracts;
using AkibaQuiz.Contracts.Dtos.Games;
using AkibaQuiz.Contracts.Models.Games;
using AkibaQuiz.Contracts.Requests;

namespace AkibaQuiz.Api.Mapping;

public static class MultimodeGameApiMapper
{
    public static GameDefinitionDto ToDto(GameDefinition definition)
        => new(definition.Id, definition.Name, definition.Author, definition.CreationDate,
            definition.IdGameMode, definition.ModeTag, definition.DraftRevision, definition.IsArchived);

    public static GameDraftDto ToDto(GameDraft draft)
        => new(
            ToDto(draft.Game),
            new CommonConfigurationDto(draft.Common.MinimumPlayers, draft.Common.MaximumPlayers,
                draft.Common.SessionTimeLimitSeconds),
            draft.ConfigurationSchemaVersion,
            draft.LegacyCompatible,
            draft.Arcade is null ? null : new ArcadeConfigurationDto(
                draft.Arcade.Rounds.Select(r => new ArcadeRoundDto(
                    r.Id, r.Position, r.Questions.Select(q => new ArcadeRoundQuestionDto(
                        q.Id, q.Position, q.IdQuestionAnswer, q.IdQCMQuestion,
                        q.IdListQuestionsAnswers)).ToList())).ToList()),
            draft.Rush is null ? null : new RushConfigurationDto(
                ToDto(draft.Rush.Board), new RushObjectiveDto(RushObjectiveConfiguration.Rule)),
            draft.Quest is null ? null : new QuestConfigurationDto(
                ToDto(draft.Quest.Board),
                new QuestObjectiveDto(draft.Quest.Objective.FinishCellId,
                    draft.Quest.Objective.Stages.Select(s => new QuestStageDto(
                        s.Id, StageKindToWire(s.Kind), s.Label)).ToList())));

    private static BoardConfigurationDto ToDto(BoardConfiguration board)
        => new(board.BoardLayoutVersionId, board.TurnTimeLimitSeconds);

    public static SaveMultimodeGameRequest ToRequest(SaveGameDraftDto? dto)
    {
        if (dto is null || dto.Common is null)
            throw new ApiValidationException("La configuration commune est obligatoire.");

        // Map every supplied configuration. Do not silently drop extraneous modes:
        // the application service rejects multiple or non-matching configurations.
        return new SaveMultimodeGameRequest
        {
            Name = dto.Name ?? string.Empty,
            ModeTag = dto.ModeTag ?? string.Empty,
            ExpectedDraftRevision = dto.ExpectedDraftRevision,
            Common = new CommonGameConfiguration
            {
                MinimumPlayers = dto.Common.MinimumPlayers,
                MaximumPlayers = dto.Common.MaximumPlayers,
                SessionTimeLimitSeconds = dto.Common.SessionTimeLimitSeconds
            },
            Arcade = dto.Arcade is null ? null : ToRequest(dto.Arcade),
            Rush = dto.Rush is null ? null : ToRequest(dto.Rush),
            Quest = dto.Quest is null ? null : ToRequest(dto.Quest)
        };
    }

    private static SaveArcadeConfiguration ToRequest(ArcadeConfigurationWriteDto dto)
    {
        if (dto.Rounds is null)
            throw new ApiValidationException("Liste des manches Arcade absente.");

        var rounds = new List<SaveGameRoundRequest>();
        foreach (var round in dto.Rounds)
        {
            if (round?.Questions is null)
                throw new ApiValidationException("Manche ou liste de questions invalide.");
            var questions = new List<SaveRoundQuestionRequest>();
            foreach (var question in round.Questions)
            {
                if (question is null)
                    throw new ApiValidationException("Question de manche invalide.");
                questions.Add(new SaveRoundQuestionRequest
                {
                    Position = question.Position,
                    IdQuestionAnswer = question.IdQuestionAnswer,
                    IdQCMQuestion = question.IdQCMQuestion,
                    IdListQuestionsAnswers = question.IdListQuestionsAnswers
                });
            }
            rounds.Add(new SaveGameRoundRequest { Position = round.Position, Questions = questions });
        }
        return new SaveArcadeConfiguration { Rounds = rounds };
    }

    private static BoardConfiguration ToRequest(BoardConfigurationWriteDto? dto)
    {
        if (dto is null) throw new ApiValidationException("Configuration de plateau absente.");
        return new BoardConfiguration
        {
            BoardLayoutVersionId = dto.BoardLayoutVersionId,
            TurnTimeLimitSeconds = dto.TurnTimeLimitSeconds
        };
    }

    private static RushConfiguration ToRequest(RushConfigurationWriteDto dto)
    {
        if (dto.Objective is null) throw new ApiValidationException("Objectif Rush absent.");
        return new RushConfiguration
        {
            Board = ToRequest(dto.Board),
            Objective = new RushObjectiveConfiguration()
        };
    }

    private static QuestConfiguration ToRequest(QuestConfigurationWriteDto dto)
    {
        if (dto.Objective?.Stages is null)
            throw new ApiValidationException("Objectif ou liste d'étapes Quest absent.");

        var stages = new List<QuestStageConfiguration>();
        foreach (var stage in dto.Objective.Stages)
        {
            if (stage is null) throw new ApiValidationException("Étape Quest invalide.");
            stages.Add(new QuestStageConfiguration
            {
                Id = stage.Id ?? string.Empty,
                Kind = StageKindFromWire(stage.Kind),
                Label = stage.Label
            });
        }
        return new QuestConfiguration
        {
            Board = ToRequest(dto.Board),
            Objective = new QuestObjectiveConfiguration
            {
                FinishCellId = dto.Objective.FinishCellId,
                Stages = stages
            }
        };
    }

    private static QuestStageKind StageKindFromWire(string? kind) => kind switch
    {
        "collect" => QuestStageKind.Collect,
        "unlock" => QuestStageKind.Unlock,
        _ => throw new ApiValidationException("Type d'étape Quest inconnu. Utiliser collect ou unlock.")
    };

    private static string StageKindToWire(QuestStageKind kind) => kind switch
    {
        QuestStageKind.Collect => "collect",
        QuestStageKind.Unlock => "unlock",
        _ => throw new ApiConflictException("Type d'étape Quest enregistré inconnu.")
    };
}
