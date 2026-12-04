using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using AkibaQuiz.Application.Interfaces.References;
using AkibaQuiz.Contracts.Models;
using AkibaQuiz.Contracts.Models.References;

namespace AkibaQuiz.Application.Services.References;

public sealed class TagLookupService(
    ITagLookupRepository repository)
    : ITagLookupService
{
    public const int MinimumTermLength = 2;

    public const int MaximumTermLength = 80;

    public const int MaximumResultCount = 50;


    public async Task<TagLookupResult> SearchAsync(
        string? term,
        int limit = 20,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        term = term?.Trim() ?? string.Empty;

        if (term.Length < MinimumTermLength)
        {
            return new TagLookupResult();
        }

        if (term.Length > MaximumTermLength)
        {
            throw new ArgumentOutOfRangeException(
                nameof(term),
                "La recherche est limitée à 80 caractères.");
        }

        limit = Math.Clamp(
            limit,
            1,
            MaximumResultCount);

        var result = await repository.SearchAsync(
            term,
            limit + 1,
            ct);

        return new TagLookupResult
        {
            Items = result.Take(limit).ToList(),

            HasMore = result.Count > limit
        };
    }


    public async Task<IReadOnlyList<TagModel>> GetByIdsAsync(
        IEnumerable<long>? ids,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        var selectedIds =
            (ids ?? Array.Empty<long>())
            .Where(id => id > 0)
            .Distinct()
            .ToArray();

        if (selectedIds.Length == 0)
        {
            return Array.Empty<TagModel>();
        }

        return await repository.GetByIdsAsync(
            selectedIds,
            ct);
    }
}