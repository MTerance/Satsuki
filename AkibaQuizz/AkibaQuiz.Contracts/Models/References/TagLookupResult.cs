using System;
using System.Collections.Generic;
using AkibaQuiz.Contracts.Models;

namespace AkibaQuiz.Contracts.Models.References;

public sealed class TagLookupResult
{
    public IReadOnlyList<TagModel> Items { get; init; }
        = Array.Empty<TagModel>();

    public bool HasMore { get; init; }
}