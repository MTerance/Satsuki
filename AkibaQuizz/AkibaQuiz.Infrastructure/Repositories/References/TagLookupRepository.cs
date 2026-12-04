using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using AkibaQuiz.Application.Interfaces.References;
using AkibaQuiz.Contracts.Models;
using AkibaQuiz.Infrastructure.Database;

using Dapper;
using Microsoft.Extensions.Logging;

namespace AkibaQuiz.Infrastructure.Repositories.References;

public sealed class TagLookupRepository(
    SqliteConnectionFactory factory,
    ILogger<TagLookupRepository> logger)
    : ITagLookupRepository
{
    private const int IdBatchSize = 200;

    // ========================================
    // RECHERCHE DE TAGS
    // ========================================

    public async Task<IReadOnlyList<TagModel>> SearchAsync(
        string term,
        int limit,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        var stopwatch = Stopwatch.StartNew();

        await using var db =
            await factory.OpenReadOnlyAsync(ct);

        db.CreateFunction<string?, string>(
            "akiba_tag_fold",
            Fold,
            isDeterministic: true);

        var normalizedTerm = Fold(term);

        const string sql = """
            WITH NormalizedTags AS
            (
                SELECT
                    Id,
                    Name,
                    Color,
                    akiba_tag_fold(Name) AS SearchName
                FROM Tags
            )
            SELECT
                Id,
                Name,
                Color
            FROM NormalizedTags
            WHERE instr(SearchName, @Term) > 0
            ORDER BY
                CASE
                    WHEN SearchName = @Term THEN 0
                    WHEN instr(SearchName, @Term) = 1 THEN 1
                    ELSE 2
                END,
                SearchName,
                Id
            LIMIT @Limit;
            """;

        var result = (
            await db.QueryAsync<TagModel>(
                new CommandDefinition(
                    sql,
                    new
                    {
                        Term = normalizedTerm,
                        Limit = limit
                    },
                    cancellationToken: ct)))
            .ToList();

        stopwatch.Stop();

        logger.LogInformation(
            "TAG LOOKUP PERF Returned={Returned} " +
            "Limit={Limit} TotalMs={TotalMs:F2}",
            result.Count,
            limit,
            stopwatch.Elapsed.TotalMilliseconds);

        return result;
    }


    // ========================================
    // CHARGEMENT PAR IDENTIFIANTS
    // ========================================

    public async Task<IReadOnlyList<TagModel>> GetByIdsAsync(
        IReadOnlyCollection<long> ids,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        if (ids.Count == 0)
        {
            return Array.Empty<TagModel>();
        }

        await using var db =
            await factory.OpenReadOnlyAsync(ct);

        const string sql = """
            SELECT Id, Name, Color
            FROM Tags
            WHERE Id IN @Ids
            ORDER BY Id;
            """;

        var result = new List<TagModel>();

        foreach (var batch in ids.Chunk(IdBatchSize))
        {
            ct.ThrowIfCancellationRequested();

            var items =
                await db.QueryAsync<TagModel>(
                    new CommandDefinition(
                        sql,
                        new { Ids = batch },
                        cancellationToken: ct));

            result.AddRange(items);
        }

        return result
            .OrderBy(t => t.Id)
            .ToList();
    }


    // ========================================
    // NORMALISATION DES NOMS
    // ========================================

    private static string Fold(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        var decomposed =
            value.Normalize(NormalizationForm.FormD);

        var builder =
            new StringBuilder(decomposed.Length);

        bool latinBase = false;

        foreach (var character in decomposed)
        {
            var category =
                CharUnicodeInfo.GetUnicodeCategory(character);

            if (category is
                UnicodeCategory.NonSpacingMark or
                UnicodeCategory.SpacingCombiningMark or
                UnicodeCategory.EnclosingMark)
            {
                if (!latinBase)
                {
                    builder.Append(character);
                }

                continue;
            }

            latinBase =
                character is >= 'A' and <= 'Z' ||
                character is >= 'a' and <= 'z';

            builder.Append(character);
        }

        return builder
            .ToString()
            .Normalize(NormalizationForm.FormC)
            .ToUpperInvariant();
    }
}