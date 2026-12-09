using AkibaQuiz.Contracts.Models.Media;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace AkibaQuiz.Application.Interfaces.Media;

public interface IMediaPreviewService
{
    Task<MediaPreviewResult> ResolveAsync(
        string path,
        CancellationToken ct = default);

    Task<IReadOnlyList<MediaPreviewResult>> ResolveManyAsync(
        IReadOnlyList<string> paths,
        CancellationToken ct = default);
}