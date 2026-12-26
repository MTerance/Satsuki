using AkibaQuiz.Contracts.Models.Stages;
using System.Text.Json.Serialization;

namespace AkibaQuiz.Contracts.Models.Boards;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record BoardNetworkInput
{
    // Diameter across opposite vertices of a regular hexagon, in Godot world units.
    public double DefaultDiameter {get;init;}=2;
    public double MinimumSpacing {get;init;}=0;
    public List<BoardLinkInput> Links {get;init;}=[];
}
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record BoardLinkInput
{
    public required string LinkId {get;init;}
    public required string FromCellId {get;init;}
    public required string ToCellId {get;init;}
    public required bool Bidirectional {get;init;}
    // Empty iff both cells lie on the same traversable surface.
    public required List<BoardLinkStep> Steps {get;init;}
}
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record BoardLinkStep
{
    public required string ConnectionId {get;init;}
    public required bool Reverse {get;init;}
}
public sealed record BoardLinkPath(string LinkId,IReadOnlyList<StageVector> Points);
public sealed record BoardIssue(string Code,string Message,string? CellId=null,string? OtherCellId=null);
public sealed record BoardNetworkReport(IReadOnlyList<BoardIssue> Geometry,
    IReadOnlyList<BoardIssue> Rush,IReadOnlyList<BoardIssue> Quest);
