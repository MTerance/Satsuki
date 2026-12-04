using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using AkibaQuiz.Contracts.Models;
using AkibaQuiz.Contracts.Models.References;

namespace AkibaQuiz.Application.Interfaces.References;

public interface ITagLookupService
{
    Task<TagLookupResult> SearchAsync(
        string? term,
        int limit = 20,
        CancellationToken ct = default);

    Task<IReadOnlyList<TagModel>> GetByIdsAsync(
        IEnumerable<long>? ids,
        CancellationToken ct = default);
}