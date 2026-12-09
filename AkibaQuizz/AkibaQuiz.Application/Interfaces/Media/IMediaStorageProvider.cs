using AkibaQuiz.Contracts.Models.Media;
using System.Threading;
using System.Threading.Tasks;

namespace AkibaQuiz.Application.Interfaces.Media;

public interface IMediaStorageProvider
{
    Task<MediaStorageFileInfo?> GetFileInfoAsync(
        string path,
        CancellationToken ct = default);
    /// <summary>
    /// Ouvre le flux binaire du média original.
    /// </summary>
    /// <remarks>
    /// Le flux doit être utilisé uniquement en lecture.
    /// L'appelant est responsable de sa libération.
    /// </remarks>
    Task<Stream?> OpenReadAsync(
        string path,
        CancellationToken ct = default);
}