using AkibaQuiz.Contracts.Models.Stages;
using System.Text.Json.Serialization;

namespace AkibaQuiz.Contracts.Models.Boards;

// Geometry-only draft. A game configuration will reference a published layout version later.
public sealed record BoardLayoutSummary(long Id,long IdGeometry,long IdCapture,string StageName,
    long GeometryVersion,string Name,long Revision,string CreatedAtUtc,string UpdatedAtUtc,int CellCount);
public sealed record BoardLayoutPage(IReadOnlyList<BoardLayoutSummary> Items,long TotalCount,int Page,int PageSize)
{
    public long TotalPages => (TotalCount+PageSize-1)/PageSize;
}
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record BoardCellInput
{
    public required string CellId {get;init;}
    public required string SurfaceId {get;init;}
    public required double U {get;init;}
    public required double V {get;init;}
    public required double RotationDegrees {get;init;}
    public string Label {get;init;}="";
    public double? Diameter {get;init;}
    public string Role {get;init;}="Normal";
}
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record BoardSurfaceGrid
{
    public required string SurfaceId {get;init;}
    public required bool Snap {get;init;}
    public required double Step {get;init;}
}
public sealed record BoardCell(BoardCellInput Placement,StageVector Position);
public sealed record BoardLayoutDraft(BoardLayoutSummary Board,IReadOnlyList<BoardCell> Cells,
    IReadOnlyList<BoardSurfaceGrid> Grids)
{
    public BoardNetworkInput Network {get;init;}=new();
    public IReadOnlyList<BoardLinkPath> Paths {get;init;}=[];
    public BoardNetworkReport Validation {get;init;}=new([],[],[]);
}
public sealed record BoardLayoutEditor(BoardLayoutDraft Draft,StageGeometryDetail Geometry,StageCaptureDetail Capture);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CreateBoardLayoutRequest
{
    public required long IdGeometry {get;init;}
    public required string Name {get;init;}
}
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SaveBoardLayoutRequest
{
    public required long ExpectedRevision {get;init;}
    public required string Name {get;init;}
    public required List<BoardCellInput> Cells {get;init;}
    public required List<BoardSurfaceGrid> Grids {get;init;}
    // Null is a legacy F4 request; allowed only while the board has no F5 customizations.
    public BoardNetworkInput? Network {get;init;}
}
public sealed record BoardLayoutStorage(BoardLayoutSummary Board,IReadOnlyList<BoardCellInput> Cells,
    IReadOnlyList<BoardSurfaceGrid> Grids)
{
    public BoardNetworkInput Network {get;init;}=new();
}
