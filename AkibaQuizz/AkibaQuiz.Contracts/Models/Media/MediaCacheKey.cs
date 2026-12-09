namespace AkibaQuiz.Contracts.Models.Media;

public sealed record MediaCacheKey(
    string TenantId,
    string SourcePath,
    long SourceSizeBytes,
    DateTime SourceLastModifiedUtc,
    string ProcessingProfile
);