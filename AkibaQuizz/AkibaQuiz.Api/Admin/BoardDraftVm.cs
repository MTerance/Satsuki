using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace AkibaQuiz.Api.Admin;

public sealed class QuestStageEditorVm
{
    public string? Id { get; set; }
    public string? Kind { get; set; }
    public string? Label { get; set; }
}

public sealed class BoardDraftVm
{
    public long? Id { get; set; }
    public long? ExpectedDraftRevision { get; set; }
    public string ModeTag { get; set; } = "";

    [Required, MinLength(2)]
    public string Name { get; set; } = "";

    // Nullable to detect a missing value on submission instead of silently
    // changing an existing setting to a default value.
    [Required, Range(2, 8)]
    public int? MinimumPlayers { get; set; }

    [Required, Range(2, 8)]
    public int? MaximumPlayers { get; set; }

    [Range(1, int.MaxValue)]
    public int? SessionTimeLimitSeconds { get; set; }

    [Range(1, int.MaxValue)]
    public int? TurnTimeLimitSeconds { get; set; }

    public List<QuestStageEditorVm> Stages { get; set; } = [];

    // Geometry belongs to the layout/Stage Studio editor (later lot).
    // Only the controller may populate these display fields.
    [BindNever]
    public long? BoardLayoutVersionId { get; set; }

    [BindNever]
    public string? FinishCellId { get; set; }
}
