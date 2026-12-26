using AkibaQuiz.Contracts;
using AkibaQuiz.Contracts.Models;
using AkibaQuiz.Contracts.Models.Challenges;
using AkibaQuiz.Contracts.Requests;

namespace AkibaQuiz.Application.Validation;

public static class ChallengeValidator
{
    public static bool KnownMode(string? mode) => mode is GameModeTags.Arcade or GameModeTags.Rush or GameModeTags.Quest;

    public static void ValidateSearch(ChallengeSearchQuery query)
    {
        if (query is null || query.Page < 1 || query.PageSize is < 1 or > 100 ||
            query.Text?.Length > 160 ||
            (!string.IsNullOrEmpty(query.TypeCode) && !ChallengeTypeCodes.IsKnown(query.TypeCode)) ||
            (!string.IsNullOrEmpty(query.ModeTag) && !KnownMode(query.ModeTag)) ||
            query.Status is not ("active" or "archived" or "all"))
            throw new ApiValidationException("Filtres ou pagination d'épreuves invalides.");
    }

    public static void Validate(long? id, SaveChallengeRequest request)
    {
        if (request is null || id is <= 0 ||
            (id.HasValue ? request.ExpectedRevision is null or <= 0 : request.ExpectedRevision.HasValue))
            throw new ApiValidationException("Identifiant ou révision d'épreuve invalide.");

        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Trim().Length is < 2 or > 200 ||
            !ChallengeTypeCodes.IsKnown(request.TypeCode))
            throw new ApiValidationException("Nom (2 à 200 caractères) ou type d'épreuve invalide.");

        if (request.ModeTags is null || request.ModeTags.Count is < 1 or > 3 ||
            request.ModeTags.Any(m => !KnownMode(m)) ||
            request.ModeTags.Distinct(StringComparer.Ordinal).Count() != request.ModeTags.Count)
            throw new ApiValidationException("Sélectionner un ou plusieurs modes officiels distincts.");

        if (request.IdQuestionAnswer is <= 0 || request.IdQCMQuestion is <= 0 ||
            request.IdMedia is <= 0 || request.BaseChallengeId is <= 0)
            throw new ApiValidationException("Une référence doit être strictement positive.");

        bool qa = request.IdQuestionAnswer.HasValue;
        bool qcm = request.IdQCMQuestion.HasValue;
        bool media = request.IdMedia.HasValue;
        bool basis = request.BaseChallengeId.HasValue;
        bool estimation = request.Estimation is not null;
        bool video = request.Video is not null;

        bool shape = request.TypeCode switch
        {
            ChallengeTypeCodes.QuestionAnswer => qa && !qcm && !media && !basis && !estimation && !video,
            ChallengeTypeCodes.QcmSingle or ChallengeTypeCodes.TrueFalse or ChallengeTypeCodes.QcmMultiple =>
                !qa && qcm && !media && !basis && !estimation && !video,
            ChallengeTypeCodes.Estimation => !qa && !qcm && !media && !basis && estimation && !video,
            ChallengeTypeCodes.VideoExtract => qa != qcm && media && !basis && !estimation && video,
            ChallengeTypeCodes.Risk or ChallengeTypeCodes.AllOrNothing =>
                !qa && !qcm && !media && basis && !estimation && !video && request.BaseChallengeId != id,
            _ => false
        };
        if (!shape) throw new ApiValidationException("Références ou paramètres incompatibles avec le type d'épreuve.");

        if (request.Estimation is { } e &&
            (string.IsNullOrWhiteSpace(e.Prompt) || e.Prompt.Trim().Length > 1000 ||
             e.ExpectedValue is null || e.Tolerance is null or < 0 || e.Unit?.Length > 40))
            throw new ApiValidationException("Estimation : énoncé, valeur attendue et tolérance positive ou nulle requis.");

        if (request.Video is { } v &&
            (v.StartSeconds is null or < 0 || (v.EndSeconds.HasValue && v.EndSeconds <= v.StartSeconds)))
            throw new ApiValidationException("Vidéo : début positif ou nul, fin facultative strictement supérieure au début.");
    }
}
