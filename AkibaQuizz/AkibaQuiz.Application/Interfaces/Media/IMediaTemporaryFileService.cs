namespace AkibaQuiz.Application.Interfaces.Media;

public interface IMediaTemporaryFileService
{
    Task<IMediaTemporaryWorkspace> CreateAsync(
        string orchardPath,
        CancellationToken ct = default);
}