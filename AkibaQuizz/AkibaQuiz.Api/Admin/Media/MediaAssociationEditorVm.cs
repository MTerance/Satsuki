using System.Collections.Generic;
using AkibaQuiz.Contracts.Models.Media;

namespace AkibaQuiz.Api.Admin.Media;

public sealed class MediaAssociationEditorVm
{
    // ========================================
    // IDENTIFICATION DU COMPOSANT
    // ========================================

    public string Id { get; init; }
        = "akiba-media-association-editor";

    public string Title { get; init; }
        = "Médias associés";


    // ========================================
    // MEDIATHEQUE ASSOCIEE
    // ========================================

    public required string PickerId { get; init; }


    // ========================================
    // DONNEES INITIALES
    // ========================================

    public string InitialJson { get; init; }
        = "[]";


    // ========================================
    // CONFIGURATION METIER
    // ========================================

    public int MaxAssociations =>
        QuizMediaRules.MaxAssociations;

    public IReadOnlyList<string> SupportedPhases =>
        QuizMediaRules.SupportedPhases;

    public string DefaultPhase =>
        QuizMediaRules.DefaultPhase;
}