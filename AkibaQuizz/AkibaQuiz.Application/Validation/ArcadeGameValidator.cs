using AkibaQuiz.Contracts;
using AkibaQuiz.Contracts.Requests;

namespace AkibaQuiz.Application.Validation;

public static class ArcadeGameValidator
{
    public static void Validate(SaveGameRequest value)
    {
        ArgumentNullException.ThrowIfNull(value);

        // ========================================
        // Validation du Game
        // ========================================

        if (string.IsNullOrWhiteSpace(value.Name) ||
            value.Name.Trim().Length < 2)
        {
            throw new ApiValidationException(
                "Le nom du Game doit contenir au moins deux caractères.");
        }

        if (value.Rounds is null || value.Rounds.Count == 0)
        {
            throw new ApiValidationException(
                "Le Game doit contenir au moins une manche.");
        }

        // ========================================
        // Validation des manches
        // ========================================

        for (int i = 0; i < value.Rounds.Count; i++)
        {
            var round = value.Rounds[i];

            long expectedRoundPosition = i + 1L;

            if (round is null)
            {
                throw new ApiValidationException(
                    $"La manche {expectedRoundPosition} est invalide.");
            }

            if (round.Position != expectedRoundPosition)
            {
                throw new ApiValidationException(
                    $"Position de manche invalide. " +
                    $"Attendue : {expectedRoundPosition}, " +
                    $"reçue : {round.Position}.");
            }

            if (round.Questions is null ||
                round.Questions.Count == 0)
            {
                throw new ApiValidationException(
                    $"La manche {round.Position} doit contenir " +
                    "au moins une question.");
            }

            var references = new HashSet<(string Type, long Id)>();

            // ========================================
            // Validation des questions
            // ========================================

            for (int j = 0; j < round.Questions.Count; j++)
            {
                var question = round.Questions[j];

                long expectedQuestionPosition = j + 1L;

                if (question is null)
                {
                    throw new ApiValidationException(
                        $"La question {expectedQuestionPosition} " +
                        $"de la manche {round.Position} est invalide.");
                }

                if (question.Position != expectedQuestionPosition)
                {
                    throw new ApiValidationException(
                        $"Position de question invalide dans " +
                        $"la manche {round.Position}. " +
                        $"Attendue : {expectedQuestionPosition}, " +
                        $"reçue : {question.Position}.");
                }

                // ========================================
                // Exclusivité des références QA / QCM
                // ========================================

                var validQA = question.IdQuestionAnswer is > 0;
                var validQcm = question.IdQCMQuestion is > 0;

                if (question.IdListQuestionsAnswers.HasValue ||
                    validQA == validQcm ||
                    (question.IdQuestionAnswer.HasValue && !validQA) ||
                    (question.IdQCMQuestion.HasValue && !validQcm))
                {
                    throw new ApiValidationException(
                        $"Référence invalide pour la question " +
                        $"{question.Position} de la manche " +
                        $"{round.Position}. " +
                        "Utiliser exactement une référence " +
                        "QuestionAnswer ou QCM.");
                }

                // ========================================
                // Détection des doublons
                // ========================================

                var reference = validQA
                    ? ("QA", question.IdQuestionAnswer!.Value)
                    : ("QCM", question.IdQCMQuestion!.Value);

                if (!references.Add(reference))
                {
                    throw new ApiValidationException(
                        $"La question {reference.Item1} " +
                        $"#{reference.Item2} est présente plusieurs fois " +
                        $"dans la manche {round.Position}.");
                }
            }
        }
    }
}
