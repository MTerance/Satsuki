namespace AkibaQuiz.Contracts.Models.Stages;

// SSS stage-surfaces.json v2. These are author-defined planes and transitions,
// not validated paths, game cells, or published boards.
public sealed record StageGeometryManifest
{
    public required int SchemaVersion { get; init; }
    public required string StageId { get; init; }
    public required string CaptureRevision { get; init; }
    public required string ImageSha256 { get; init; }
    public required string ProfileId { get; init; }
    public required StageCoordinateSystem CoordinateSystem { get; init; }
    public required string SpatialValidation { get; init; }
    public required List<StageSurface> Surfaces { get; init; }
    public required List<StageConnection> Connections { get; init; }
    public required string SurfaceRevision { get; init; }
    public required DateTimeOffset ExportedAtUtc { get; init; }
}
public sealed record StageCoordinateSystem
{
    public required string Handedness { get; init; }
    public required string Up { get; init; }
    public required string Forward { get; init; }
    public required string Right { get; init; }
    public required string Units { get; init; }
    public required string EulerOrder { get; init; }
}
public sealed record StageVector
{
    public required double X { get; init; }
    public required double Y { get; init; }
    public required double Z { get; init; }
}
public sealed record StageSurface
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Level { get; init; }
    public required StageVector Center { get; init; }
    public required StageVector RotationDegrees { get; init; }
    public required double Width { get; init; }
    public required double Depth { get; init; }
    public required bool PlacementAllowed { get; init; }
    public required bool TraversalAllowed { get; init; }
    public required StageVector AxisU { get; init; }
    public required StageVector AxisV { get; init; }
    public required StageVector Normal { get; init; }
    public required List<StageVector> Vertices { get; init; }
    public required List<int> TriangleIndices { get; init; }
}
public sealed record StageAnchor
{
    public required string SurfaceId { get; init; }
    public required double U { get; init; }
    public required double V { get; init; }
    public required StageVector Position { get; init; }
}
public sealed record StageConnection
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Kind { get; init; }
    public required bool Bidirectional { get; init; }
    public required StageAnchor From { get; init; }
    public required StageAnchor To { get; init; }
}
public sealed record StageGeometryPackage(StageGeometryManifest Manifest,string ManifestJson);
public sealed record StageGeometrySummary(long Id,long IdStage,long IdCapture,string ProfileId,long VersionNumber,
    string SurfaceRevision,string ExportedAtUtc,string ImportedAtUtc,int SurfaceCount,int ConnectionCount);
public sealed record StageGeometryDetail(StageGeometrySummary Geometry,StageGeometryManifest Manifest);
public sealed record StageGeometryPage(long IdCapture,IReadOnlyList<StageGeometrySummary> Items,long TotalCount,int Page,int PageSize)
{
    public long TotalPages => (TotalCount + PageSize - 1) / PageSize;
}
public sealed record StageGeometryFile(StageGeometryDetail Detail,string ManifestJson);
public sealed record StageGeometryImportResult(bool Created,StageGeometrySummary Geometry);
