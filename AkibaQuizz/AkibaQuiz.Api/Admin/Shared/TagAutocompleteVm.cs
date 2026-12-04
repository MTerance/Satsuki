using System;
using System.Collections.Generic;
using AkibaQuiz.Contracts.Models;

namespace AkibaQuiz.Api.Admin.Shared;

public sealed class TagAutocompleteVm
{
    public string Id { get; init; }
        = "akiba-tag-autocomplete";

    public string FieldName { get; init; }
        = "TagIds";

    public string Label { get; init; }
        = "Tags associés";

    public string Placeholder { get; init; }
        = "Rechercher un tag...";

    public bool Multiple { get; init; } = true;

    public string EmptyValue { get; init; }
        = string.Empty;

    public IReadOnlyList<TagModel> SelectedTags { get; init; }
        = Array.Empty<TagModel>();

    public string EmptySelectionText { get; init; }
        = "Aucun tag sélectionné";
}