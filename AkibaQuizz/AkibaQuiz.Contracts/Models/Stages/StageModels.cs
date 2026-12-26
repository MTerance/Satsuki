namespace AkibaQuiz.Contracts.Models.Stages;

// SSS stage.json v1. This describes a capture, not a playable board.
public sealed record StageManifest
{
    public required int SchemaVersion { get; init; }
    public required string StageId { get; init; }
    public required string Name { get; init; }
    public required string ScenePath { get; init; }
    public required string CaptureRevision { get; init; }
    public required DateTimeOffset ExportedAtUtc { get; init; }
    public required StageMap Map { get; init; }
}

public sealed record StageMap
{
    public required string ImageFile { get; init; }
    public required int WidthPx { get; init; }
    public required int HeightPx { get; init; }
    public required string ImageSha256 { get; init; }
    public required StageBounds Bounds { get; init; }
    public required StageHeightRange GeometryHeightRange { get; init; }
    public required string Projection { get; init; }
    public required string ImageXAxis { get; init; }
    public required string ImageYAxis { get; init; }
}
public sealed record StageBounds
{
    public required double MinX { get; init; }
    public required double MaxX { get; init; }
    public required double MinZ { get; init; }
    public required double MaxZ { get; init; }
}
public sealed record StageHeightRange
{
    public required double MinY { get; init; }
    public required double MaxY { get; init; }
}

public sealed class StageSearchQuery
{
    public string? Text { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 25;
}

public sealed record StageCaptureSummary(
    long Id, long IdStage, long VersionNumber, string StageId, string Name,
    string ScenePath, string CaptureRevision, string ExportedAtUtc, string ImportedAtUtc,
    int WidthPx, int HeightPx, string ImageSha256);
public sealed record StageSummary(long Id, string StageId, long CaptureCount, StageCaptureSummary LastImported);
public sealed record StagePage(IReadOnlyList<StageSummary> Items, long TotalCount, int Page, int PageSize)
{
    public long TotalPages => (TotalCount + PageSize - 1) / PageSize;
}
public sealed record StageHistoryPage(long IdStage, string StageId, IReadOnlyList<StageCaptureSummary> Items,
    long TotalCount, int Page, int PageSize)
{
    public long TotalPages => (TotalCount + PageSize - 1) / PageSize;
}
public sealed record StageCaptureDetail(StageCaptureSummary Capture, StageManifest Manifest);
public sealed record StageImportResult(bool Created, StageCaptureDetail Detail)
{
    public StageGeometryImportResult? Geometry { get; init; }
}

// Binary data never included in catalogue/detail JSON.
public sealed record StagePackage(StageManifest Manifest, string ManifestJson, string SemanticSha256, byte[] Png)
{
    public StageGeometryPackage? Geometry { get; init; }
}
public sealed record StageCaptureFile(StageCaptureDetail Detail, byte[] Png);
