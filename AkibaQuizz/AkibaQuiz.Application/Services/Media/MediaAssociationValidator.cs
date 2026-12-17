// ============================================
// AKIBA QUIZ SHOW
// Media Association Validator
// Version 1.0.0
// Validation des associations multimédias
// ============================================

using System;
using System.Collections.Generic;
using AkibaQuiz.Contracts;
using AkibaQuiz.Contracts.Models.Media;
using AkibaQuiz.Contracts.Requests;

namespace AkibaQuiz.Application.Services.Media;

/// <summary>
/// Validation commune des associations multimédias
/// utilisées par les questions et les QCM.
/// </summary>
public static class MediaAssociationValidator
{
    /// <summary>
    /// Valide la structure et les règles métier
    /// communes d'une collection d'associations.
    /// </summary>
    /// <param name="medias">
    /// Associations multimédias à enregistrer.
    /// </param>
    /// <exception cref="ApiValidationException">
    /// Une ou plusieurs associations sont invalides.
    /// </exception>
    public static void Validate(
        IReadOnlyList<SaveMediaAssociationRequest>? medias)
    {
        // ========================================
        // 1. VALIDATION DE LA COLLECTION
        // ========================================

        if (medias is null)
        {
            throw new ApiValidationException(
                "La liste des associations multimédias est obligatoire.");
        }


        // ========================================
        // 2. LIMITE DES ASSOCIATIONS
        // ========================================

        if (medias.Count >
            QuizMediaRules.MaxAssociations)
        {
            throw new ApiValidationException(
                $"Le nombre maximal d'associations multimédias " +
                $"est de {QuizMediaRules.MaxAssociations}.");
        }


        // ========================================
        // 3. DETECTION DES DOUBLONS
        // ========================================

        var associations = new HashSet<(
            long IdMedia,
            string Phase)>();


        // ========================================
        // 4. VALIDATION INDIVIDUELLE
        // ========================================

        for (var index = 0;
             index < medias.Count;
             index++)
        {
            var media = medias[index];

            var position = index + 1;


            // ------------------------------------
            // 4.1. Association obligatoire
            // ------------------------------------

            if (media is null)
            {
                throw new ApiValidationException(
                    $"L'association multimédia #{position} " +
                    "est invalide.");
            }


            // ------------------------------------
            // 4.2. Identifiant média
            // ------------------------------------

            if (media.IdMedia <= 0)
            {
                throw new ApiValidationException(
                    $"L'identifiant du média de l'association " +
                    $"#{position} est invalide.");
            }


            // ------------------------------------
            // 4.3. Phase obligatoire
            // ------------------------------------

            if (string.IsNullOrWhiteSpace(
                media.TypeDisplay))
            {
                throw new ApiValidationException(
                    $"La phase de l'association multimédia " +
                    $"#{position} est obligatoire.");
            }


            // ------------------------------------
            // 4.4. Domaine des phases
            // ------------------------------------

            if (!QuizMediaRules.IsSupportedPhase(
                media.TypeDisplay))
            {
                throw new ApiValidationException(
                    $"La phase '{media.TypeDisplay}' de " +
                    $"l'association multimédia #{position} " +
                    "n'est pas autorisée. " +
                    "Phases autorisées : " +
                    string.Join(", ", QuizMediaRules.SupportedPhases) +
                    ".");
            }

            // ------------------------------------
            // 4.5. Unicité média / phase
            // ------------------------------------

            var key = (
                media.IdMedia,
                media.TypeDisplay);

            if (!associations.Add(key))
            {
                throw new ApiValidationException(
                    $"Le média #{media.IdMedia} est déjà " +
                    $"associé à la phase '{media.TypeDisplay}'.");
            }
        }
    }
}