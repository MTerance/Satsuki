using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using AkibaQuiz.Contracts;
using AkibaQuiz.Contracts.Models.Stages;

namespace AkibaQuiz.Application.Validation;

public static class StageGeometryReader
{
    public const int MaxManifestBytes = 4 * 1024 * 1024;
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy=JsonNamingPolicy.CamelCase, PropertyNameCaseInsensitive=false,
        UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow, MaxDepth=16
    };
    private static void Require(bool ok,string message)
    {
        if (!ok) throw new ApiValidationException(message);
    }
    private static bool Text(string? x,int max)=>!string.IsNullOrWhiteSpace(x)&&x.Length<=max&&!x.Any(char.IsControl);
    private static bool Id(string? x)=>Guid.TryParseExact(x,"D",out var id)&&id!=Guid.Empty;
    private static bool Digest(string? x)=>x is {Length:64}&&x.All(c=>c is >= '0' and <= '9' or >= 'a' and <= 'f');
    private static bool Vec(StageVector? p,double limit)=>p is not null&&new[]{p.X,p.Y,p.Z}.All(x=>double.IsFinite(x)&&Math.Abs(x)<=limit);
    private static StageVector V(double x,double y,double z)=>new(){X=x,Y=y,Z=z};
    private static StageVector Plus(StageVector a,StageVector b)=>V(a.X+b.X,a.Y+b.Y,a.Z+b.Z);
    private static StageVector Scale(StageVector a,double k)=>V(a.X*k,a.Y*k,a.Z*k);
    private static bool Near(StageVector a,StageVector b,double tolerance=1e-5)=>
        Math.Abs(a.X-b.X)<=tolerance&&Math.Abs(a.Y-b.Y)<=tolerance&&Math.Abs(a.Z-b.Z)<=tolerance;

    // SSS hashes the exact compact JSON tokens before adding surfaceRevision and exportedAtUtc.
    // Preserve escapes, numeric tokens and property order, not a deserialized re-encoding.
    public static string RevisionPayload(string raw)
    {
        var builder=new StringBuilder(raw.Length);
        bool inString=false,escaped=false;
        foreach(char ch in raw)
        {
            if(inString)
            {
                builder.Append(ch);
                if(escaped)escaped=false;
                else if(ch=='\\')escaped=true;
                else if(ch=='"')inString=false;
            }
            else if(ch is not (' ' or '\t' or '\r' or '\n'))
            {
                builder.Append(ch);
                if(ch=='"')inString=true;
            }
        }
        var compact=builder.ToString();
        int offset=compact.LastIndexOf(",\"surfaceRevision\":",StringComparison.Ordinal);
        Require(offset>0,"Empreinte de géométrie mal placée.");
        return compact[..offset]+"}";
    }

    private static void CheckProperties(JsonElement element)
    {
        if(element.ValueKind==JsonValueKind.Object)
        {
            var names=new HashSet<string>(StringComparer.Ordinal);
            foreach(var p in element.EnumerateObject())
            {
                Require(names.Add(p.Name),"Propriété JSON de géométrie dupliquée.");
                CheckProperties(p.Value);
            }
        }
        else if(element.ValueKind==JsonValueKind.Array)
            foreach(var item in element.EnumerateArray()) CheckProperties(item);
    }
    public static StageGeometryManifest Deserialize(string json)=>
        JsonSerializer.Deserialize<StageGeometryManifest>(json,Options)
        ?? throw new ApiValidationException("Manifeste de géométrie absent.");

    public static StageGeometryPackage Read(string raw,StageManifest capture,CancellationToken ct)
    {
        try
        {
            Require(Encoding.UTF8.GetByteCount(raw)<=MaxManifestBytes,"Manifeste de géométrie trop volumineux.");
            using var doc=JsonDocument.Parse(raw,new JsonDocumentOptions{MaxDepth=16});
            Require(doc.RootElement.ValueKind==JsonValueKind.Object,"Manifeste de géométrie invalide.");
            CheckProperties(doc.RootElement);
            var keys=doc.RootElement.EnumerateObject().Select(p=>p.Name).ToArray();
            Require(keys.Length==11&&keys[^2]=="surfaceRevision"&&keys[^1]=="exportedAtUtc",
                "Ordre ou champs du manifeste de géométrie non conformes à SSS v2.");
            var m=Deserialize(raw);
            Require(m.SchemaVersion==2&&m.StageId==capture.StageId&&m.CaptureRevision==capture.CaptureRevision
                &&m.ImageSha256==capture.Map.ImageSha256,"Géométrie liée à un autre décor, capture ou PNG.");
            Require(Id(m.ProfileId)&&Digest(m.SurfaceRevision)&&m.ExportedAtUtc.Offset==TimeSpan.Zero
                &&m.ExportedAtUtc>=DateTimeOffset.UnixEpoch,"Identifiant, empreinte ou date de géométrie invalide.");
            var digest=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(RevisionPayload(raw)))).ToLowerInvariant();
            Require(digest==m.SurfaceRevision,"Empreinte SHA-256 des surfaces/connexions incorrecte.");
            var cs=m.CoordinateSystem;
            Require(cs is not null&&cs.Handedness=="right"&&cs.Up=="+Y"&&cs.Forward=="-Z"&&cs.Right=="+X"
                &&cs.Units=="godotWorldUnit"&&cs.EulerOrder=="YXZ"&&m.SpatialValidation=="authorDefinedPlanesAndLinks",
                "Système de coordonnées ou niveau de validation non supporté.");
            Require(m.Surfaces is {Count:>=1 and <=256}&&m.Connections is {Count:<=1024},"Nombre de surfaces ou connexions invalide.");
            var surfaces=new Dictionary<Guid,StageSurface>();
            var bounds=capture.Map.Bounds;
            foreach(var s in m.Surfaces)
            {
                ct.ThrowIfCancellationRequested();
                Require(s is not null&&Id(s.Id)&&Text(s.Name,100)&&Text(s.Level,40),"Surface : identité ou libellé invalide.");
                Require(surfaces.TryAdd(Guid.Parse(s.Id),s),"Identifiant de surface dupliqué.");
                Require(Vec(s.Center,1_000_000)&&Vec(s.RotationDegrees,360)&&double.IsFinite(s.Width)
                    &&double.IsFinite(s.Depth)&&s.Width is >=.05 and <=10000&&s.Depth is >=.05 and <=10000,
                    $"Dimensions, centre ou rotation invalide : {s.Name}.");
                Require(Vec(s.AxisU,1.00001)&&Vec(s.AxisV,1.00001)&&Vec(s.Normal,1.00001)&&s.Normal.Y>=.05,
                    $"Axes ou normale invalides : {s.Name}.");
                // Godot default YXZ = Ry * Rx * Rz.
                var r=s.RotationDegrees; double rx=r.X*Math.PI/180,ry=r.Y*Math.PI/180,rz=r.Z*Math.PI/180;
                double cx=Math.Cos(rx),sx=Math.Sin(rx),cy=Math.Cos(ry),sy=Math.Sin(ry),cz=Math.Cos(rz),sz=Math.Sin(rz);
                StageVector Rotate(double x,double y,double z)
                {
                    double x1=cz*x-sz*y,y1=sz*x+cz*y,y2=cx*y1-sx*z,z2=sx*y1+cx*z;
                    return V(cy*x1+sy*z2,y2,-sy*x1+cy*z2);
                }
                Require(Near(s.AxisU,Rotate(1,0,0),1e-9)&&Near(s.AxisV,Rotate(0,0,1),1e-9)&&Near(s.Normal,Rotate(0,1,0),1e-9),
                    $"Axes incohérents avec la rotation YXZ : {s.Name}.");
                Require(s.Vertices is {Count:4}&&s.TriangleIndices is not null&&s.TriangleIndices.SequenceEqual(new[]{0,1,2,0,2,3}),
                    $"Maillage rectangulaire invalide : {s.Name}.");
                int[] us=[-1,-1,1,1],vs=[-1,1,1,-1];
                for(int i=0;i<4;i++)
                {
                    var p=s.Vertices[i];
                    var expected=Plus(s.Center,Plus(Scale(s.AxisU,us[i]*s.Width/2),Scale(s.AxisV,vs[i]*s.Depth/2)));
                    Require(Vec(p,1_020_000)&&Near(p,expected),$"Sommet incohérent : {s.Name}.");
                    Require(p.X>=bounds.MinX-.001&&p.X<=bounds.MaxX+.001&&p.Z>=bounds.MinZ-.001&&p.Z<=bounds.MaxZ+.001,
                        $"Surface hors carte : {s.Name}.");
                }
            }
            var ids=new HashSet<Guid>();
            var arcs=new HashSet<(AnchorKey,AnchorKey)>();
            AnchorKey ValidateAnchor(StageAnchor a)
            {
                Require(a is not null&&Id(a.SurfaceId)&&double.IsFinite(a.U)&&double.IsFinite(a.V)
                    &&a.U is >=0 and <=1&&a.V is >=0 and <=1&&Vec(a.Position,1_020_000),"Ancrage invalide.");
                Require(surfaces.TryGetValue(Guid.Parse(a.SurfaceId),out var s)&&s!.TraversalAllowed,"Surface d'ancrage absente ou non traversable.");
                var expected=Plus(s!.Center,Plus(Scale(s.AxisU,(a.U-.5)*s.Width),Scale(s.AxisV,(a.V-.5)*s.Depth)));
                Require(Near(expected,a.Position),"Position XYZ d'ancrage incohérente.");
                return new AnchorKey(Guid.Parse(a.SurfaceId),a.U,a.V);
            }
            foreach(var c in m.Connections)
            {
                ct.ThrowIfCancellationRequested();
                Require(c is not null&&Id(c.Id)&&ids.Add(Guid.Parse(c.Id))&&Text(c.Name,100)
                    &&c.Kind is "Walk" or "Ramp" or "Stairs" or "Elevator" or "Teleport" or "Custom",
                    "Identité, nom ou type de connexion invalide.");
                var a=ValidateAnchor(c.From);var b=ValidateAnchor(c.To);
                Require(a.Surface!=b.Surface&&arcs.Add((a,b))&&(!c.Bidirectional||arcs.Add((b,a))),
                    $"Auto-connexion ou arc dupliqué : {c.Name}.");
            }
            return new StageGeometryPackage(m,raw);
        }
        catch(Exception ex) when(ex is JsonException)
        { throw new ApiValidationException("Manifeste de géométrie JSON non conforme."); }
    }
    private readonly record struct AnchorKey(Guid Surface,double U,double V);
}
