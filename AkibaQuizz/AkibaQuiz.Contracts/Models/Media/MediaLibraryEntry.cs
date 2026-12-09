using System;

namespace AkibaQuiz.Contracts.Models.Media;

public sealed class MediaLibraryEntry
{
    public string Path { get; init; } = string.Empty;

    public string Name { get; init; } = string.Empty;

    public bool IsDirectory { get; init; }

    public string? TypeMediaName { get; init; }

    public long? SizeBytes { get; init; }

    public DateTime LastModifiedUtc { get; init; }
}