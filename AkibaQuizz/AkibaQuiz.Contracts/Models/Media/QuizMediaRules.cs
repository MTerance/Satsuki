using System.Collections.Generic;
using System.IO;

namespace AkibaQuiz.Contracts.Models.Media;

public static class QuizMediaRules
{
    // ========================================
    // TYPES DE MEDIAS
    // ========================================

    public const string Image = "Image";
    public const string Audio = "Audio";
    public const string Video = "Video";

    public static IReadOnlyList<string> SupportedMediaTypes { get; }
        = System.Array.AsReadOnly(new[]
        {
            Image,
            Audio,
            Video
        });


    // ========================================
    // PHASES D'APPARITION
    // ========================================

    public const string BeforeQuestion = "BeforeQuestion";
    public const string DuringQuestion = "DuringQuestion";

    public const string BeforeAnswer = "BeforeAnswer";
    public const string DuringAnswer = "DuringAnswer";

    public const string AfterAnswer = "AfterAnswer";


    // ========================================
    // PHASE PAR DEFAUT
    // ========================================

    public const string DefaultPhase = DuringQuestion;


    // ========================================
    // DOMAINE DES PHASES
    // ========================================

    public static IReadOnlyList<string> SupportedPhases { get; }
        = System.Array.AsReadOnly(new[]
        {
            BeforeQuestion,
            DuringQuestion,
            BeforeAnswer,
            DuringAnswer,
            AfterAnswer
        });


    // ========================================
    // LIMITES METIER
    // ========================================

    public const int MaxAssociations = 30;


    // ========================================
    // VALIDATION DES TYPES
    // ========================================

    public static bool IsSupportedMediaType(string? type)
    {
        return type is Image or Audio or Video;
    }


    // ========================================
    // VALIDATION DES PHASES
    // ========================================

    public static bool IsSupportedPhase(string? phase)
    {
        return phase is
            BeforeQuestion or
            DuringQuestion or
            BeforeAnswer or
            DuringAnswer or
            AfterAnswer;
    }


    // ========================================
    // RESOLUTION DU TYPE PAR EXTENSION
    // ========================================

    public static string? GetMediaType(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return null;

        return Path.GetExtension(path)
            .ToLowerInvariant() switch
        {
            ".png" or
            ".jpg" or
            ".jpeg" or
            ".gif" or
            ".webp" => Image,

            ".mp3" or
            ".ogg" or
            ".wav" or
            ".m4a" => Audio,

            ".mp4" or
            ".webm" or
            ".mov" => Video,

            _ => null
        };
    }
}