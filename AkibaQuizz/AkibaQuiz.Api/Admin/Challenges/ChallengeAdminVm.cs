using System.ComponentModel.DataAnnotations;
using AkibaQuiz.Contracts.Models;
using AkibaQuiz.Contracts.Models.Challenges;
using AkibaQuiz.Contracts.Requests;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace AkibaQuiz.Api.Admin.Challenges;

public sealed class ChallengeCatalogVm
{
    public required ChallengeSearchQuery Filters { get; init; }
    public required ChallengePage Results { get; init; }
    public IReadOnlyList<ChallengeTypeModel> Types { get; init; } = [];
    public bool CanManage { get; init; }
    public bool CanViewAudit { get; init; }

    public static string ModeName(string tag) => tag switch
    {
        GameModeTags.Arcade => "Arcade",
        GameModeTags.Rush => "Akiba Rush",
        GameModeTags.Quest => "Akiba Quest",
        _ => tag
    };
}

public sealed class ChallengeEditVm
{
    public long? Id { get; set; }
    public long? ExpectedRevision { get; set; }

    [Required, StringLength(200, MinimumLength = 2)]
    public string Name { get; set; } = "";

    [Required]
    public string TypeCode { get; set; } = "";

    public bool Arcade { get; set; }
    public bool Rush { get; set; }
    public bool Quest { get; set; }
    public bool IsArchived { get; set; }
    public string? SourceKind { get; set; }
    public long? SourceId { get; set; }
    public long? IdMedia { get; set; }
    public long? BaseChallengeId { get; set; }
    public string? EstimationPrompt { get; set; }
    public string? ExpectedValue { get; set; }
    public string? Tolerance { get; set; }
    public string? Unit { get; set; }
    public string? VideoStartSeconds { get; set; }
    public string? VideoEndSeconds { get; set; }

    [BindNever]
    public IReadOnlyList<ChallengeTypeModel> Types { get; set; } = [];
}
