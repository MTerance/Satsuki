namespace AkibaQuiz.Contracts.Models.Media
{
    public sealed class MediaStorageFileInfo
    {
        public string Path { get; init; } = string.Empty;

        public string Filename { get; init; } = string.Empty;

        public long SizeBytes { get; init; }

        public string? MimeType { get; init; }

        public string? PublicUrl { get; init; }
        public DateTime? LastModifiedUtc { get; init; }
    }
}