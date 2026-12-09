using AkibaQuiz.Contracts.Models.Media;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace AkibaQuiz.Application.Interfaces.Media;

public interface IMediaLibraryReader
{
    Task<IReadOnlyList<MediaLibraryEntry>?>
        ReadFolderAsync(
            string folder,
            CancellationToken ct = default);
}