using System.Text.Json.Serialization;

namespace AkibaQuiz.Contracts.Models.Boards;

public sealed record MechanicNumberSpec(string Key,string Label,long Minimum,long Maximum,long DefaultValue);
public sealed record MechanicTypeSpec(string Kind,string Type,string Label,string Description,
    IReadOnlyList<MechanicNumberSpec> Numbers,int MinChallenges=0,int MaxChallenges=0,
    int MinCategories=0,int MaxCategories=0,string? FixedScope=null,bool ManualOnly=false,bool CellOnly=false);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record MechanicReference
{
    public required string Code {get;init;}
    public required long Revision {get;init;}
}
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record MechanicCondition
{
    public required string Metric {get;init;}
    public required string Operator {get;init;}
    public required long Value {get;init;}
}
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record MechanicTrigger
{
    public List<string> Sources {get;init;}=[];
    public string Logic {get;init;}="All";
    public List<MechanicCondition> Conditions {get;init;}=[];
    public string Scope {get;init;}="Player";
    public string Mascot {get;init;}="Satsuki";
    public string Announcement {get;init;}="";
    public int CooldownTurns {get;init;}
    public int? MaxOccurrences {get;init;}
    public int? RandomChancePercent {get;init;}
}
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record MechanicConfiguration
{
    public List<string> ModeTags {get;init;}=[];
    public Dictionary<string,long> Numbers {get;init;}=new(StringComparer.Ordinal);
    public List<long> ChallengeIds {get;init;}=[];
    public List<long> CategoryIds {get;init;}=[];
    public MechanicTrigger? Trigger {get;init;}
}
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SaveBoardMechanicRequest
{
    public required long ExpectedRevision {get;init;}
    public required string Kind {get;init;}
    public required string Type {get;init;}
    public required string Name {get;init;}
    public string Description {get;init;}="";
    public bool IsArchived {get;init;}
    public required MechanicConfiguration Configuration {get;init;}
}
public sealed record BoardMechanicDefinition(string Code,string Kind,string Type,string Name,string Description,
    long Revision,bool IsArchived,MechanicConfiguration Configuration,string UpdatedAtUtc,IReadOnlyList<string> Issues)
{
    public bool IsSelectable=>!IsArchived&&Issues.Count==0;
}
public sealed record BoardMechanicRevision(string Code,long Revision,string AtUtc,string ActorType,string ActorId,
    string SnapshotJson);
public sealed record BoardMechanicCatalogData(IReadOnlyList<MechanicTypeSpec> Types,IReadOnlyList<BoardMechanicDefinition> Items);
