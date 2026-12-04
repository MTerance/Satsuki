using AkibaQuiz.Contracts.Models;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using System;
using System.Collections.Generic;

namespace AkibaQuiz.Api.Admin
{
    public sealed class QuestionEditorVm
    {
        public long? Id { get; set; }

        public string Question { get; set; } = "";

        public string Answer { get; set; } = "";

        public long IdCategory { get; set; }

        public List<long> TagsIds { get; set; } = new();

        [BindNever]
        public IReadOnlyList<CategoryModel> Categories
        {
            get;
            set;
        } = Array.Empty<CategoryModel>();

        [BindNever]
        public IReadOnlyList<TagModel> SelectedTags
        {
            get;
            set;
        } = Array.Empty<TagModel>();

        [BindNever]
        public IReadOnlyList<QuizMediaModel> ExistingMedia
        {
            get;
            set;
        } = Array.Empty<QuizMediaModel>();

        public string? MediaAssociationsJson
        {
            get;
            set;
        }
    }
}