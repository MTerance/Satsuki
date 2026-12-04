using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using AkibaQuiz.Contracts.Models;

namespace AkibaQuiz.Application.Interfaces.References;

public interface ITagLookupRepository
{
    Task<IReadOnlyList<TagModel>> SearchAsync(
        string term,
        int limit,
        CancellationToken ct = default);

    Task<IReadOnlyList<TagModel>> GetByIdsAsync(
        IReadOnlyCollection<long> ids,
        CancellationToken ct = default);
}