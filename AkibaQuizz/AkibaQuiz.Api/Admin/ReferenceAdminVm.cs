using System;
using System.Collections.Generic;
using AkibaQuiz.Contracts.Models.References;

namespace AkibaQuiz.Api.Admin
{
    public sealed class ReferenceAdminVm
    {
        public IReadOnlyList<CategoryUsageModel>
            Categories
        { get; set; }
            = Array.Empty<CategoryUsageModel>();

        public IReadOnlyList<TagUsageModel>
            Tags
        { get; set; }
            = Array.Empty<TagUsageModel>();

        public string ActiveTab { get; set; }
            = "categories";
    }
}