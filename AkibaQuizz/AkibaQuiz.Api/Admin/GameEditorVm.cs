using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using AkibaQuiz.Contracts.Models;

namespace AkibaQuiz.Api.Admin
{
    public sealed class GameQuestionBankItemVm
    {
        public long Id { get; set; }
        public string TypeQuestion { get; set; } = "";
        public string Label { get; set; } = "";
    }

    public sealed class GameQuestionEditorVm
    {
        public long Id { get; set; }
        public long Position { get; set; }

        public string TypeQuestion { get; set; } = "";

        public long? QuestionId { get; set; }
        public long? QcmQuestionId { get; set; }

        public string Label { get; set; } = "";
    }

    public sealed class GameRoundEditorVm
    {
        public long? Id { get; set; }
        public int Position { get; set; }
        public int QuestionCount { get; set; }

        public List<GameQuestionEditorVm> Questions
        {
            get;
            set;
        } = [];
    }

    public sealed class GameEditorVm
    {
        public long? Id { get; set; }

        [Required]
        [MinLength(1, ErrorMessage = "Le nom est obligatoire.")]
        public string Name { get; set; } = "";

        public List<GameRoundEditorVm> Rounds
        {
            get;
            set;
        } = [];

        public IReadOnlyList<CategoryModel> Categories
        {
            get;
            set;
        } = [];

        public List<GameQuestionBankItemVm> QuestionBank
        {
            get;
            set;
        } = [];

        // Numeric DraftRevision encoded as a string for the existing form transport.
        public string Revision { get; set; } = "";

        public int MinimumPlayers { get; set; } = 2;
        public int MaximumPlayers { get; set; } = 8;
        public int? SessionTimeLimitSeconds { get; set; }
    }

    public sealed class GameSaveFormVm
    {
        public long? Id { get; set; }

        public string? Revision { get; set; }

        [Required, Range(2, 8)]
        public int? MinimumPlayers { get; set; }

        [Required, Range(2, 8)]
        public int? MaximumPlayers { get; set; }

        [Range(1, int.MaxValue)]
        public int? SessionTimeLimitSeconds { get; set; }

        [Required(ErrorMessage = "composition obligatoire.")]
        public string Payload { get; set; } = "";
    }
}
