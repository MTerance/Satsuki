namespace AkibaQuiz.Infrastructure.Media.Processing;

public sealed class MediaProcessResult
{
    public int? ExitCode { get; init; }

    public string StandardOutput { get; init; }
        = string.Empty;

    public string StandardError { get; init; }
        = string.Empty;

    public TimeSpan Elapsed { get; init; }

    public string? ErrorCode { get; init; }

    public bool Success =>
        ExitCode == 0 &&
        ErrorCode is null;

    public bool TimedOut =>
        ErrorCode == "ProcessingTimeout";

    public bool OutputLimitExceeded =>
        ErrorCode == "ProcessOutputLimitExceeded";
}