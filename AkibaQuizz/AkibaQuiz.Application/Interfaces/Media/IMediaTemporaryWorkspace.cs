namespace AkibaQuiz.Application.Interfaces.Media;

public interface IMediaTemporaryWorkspace
    : IAsyncDisposable
{
    string SourcePath { get; }

    string ThumbnailPath { get; }

    Stream OpenThumbnailRead();

    Task<bool> CopySourceAsync(
        Stream source,
        long expectedSizeBytes,
        CancellationToken ct = default);
}