namespace AkibaQuiz.Application.Services.Media;

public sealed record MediaThumbnailOpenResult(
    Stream? Content,
    string? ErrorCode,
    bool FromCache = false)
{
    public bool Success =>
        Content is not null &&
        ErrorCode is null;

    public static MediaThumbnailOpenResult Failure(
        string errorCode)
    {
        return new MediaThumbnailOpenResult(
            null,
            errorCode);
    }
}