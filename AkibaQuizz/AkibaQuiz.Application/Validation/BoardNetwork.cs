using AkibaQuiz.Contracts;
using AkibaQuiz.Contracts.Models.Boards;
using AkibaQuiz.Contracts.Models.Stages;

namespace AkibaQuiz.Application.Validation;

/// <summary>Draft structure is enforced on writes; spatial and topological findings are diagnostic.</summary>
public static class BoardNetwork
{
    public const int MaxLinks=4000, MaxSteps=64, MaxTotalSteps=16000;
    private const double Epsilon=1e-7;
    public static bool IsLegacy(BoardLayoutStorage draft) =>
        draft.Network.DefaultDiameter==2 && draft.Network.MinimumSpacing==0 && draft.Network.Links.Count==0 &&
        draft.Cells.All(c=>c.Diameter is null && c.Role=="Normal");

    public static SaveBoardLayoutRequest Validate(SaveBoardLayoutRequest r,BoardLayoutStorage current,StageGeometryManifest manifest)
    {
        if(r.Network is null && !IsLegacy(current))
            throw new ApiConflictException("Ce plateau utilise le réseau F5. Rechargez l'éditeur et envoyez network pour conserver ses réglages.");
        var n=r.Network??new BoardNetworkInput();
        if(!Size(n.DefaultDiameter)||!double.IsFinite(n.MinimumSpacing)||n.MinimumSpacing is <0 or >1000 ||
           n.Links is null||n.Links.Count>MaxLinks)
            throw new ApiValidationException("Dimensions ou liste de liaisons invalides.");
        foreach(var c in r.Cells)
        {
            if(c.Diameter is double d && !Size(d) || c.Role is not ("Normal" or "Start" or "Finish"))
                throw new ApiValidationException("Diamètre ou rôle de case invalide.");
        }
        var surfaces=BoardPlacement.Surfaces(manifest);
        var cells=r.Cells.ToDictionary(c=>c.CellId,StringComparer.Ordinal);
        var connections=manifest.Connections.ToDictionary(c=>BoardPlacement.CanonicalId(c.Id),StringComparer.Ordinal);
        var ids=new HashSet<string>();
        var pairs=new HashSet<(string,string)>();
        var links=new List<BoardLinkInput>();
        int total=0;
        foreach(var l in n.Links)
        {
            if(l is null||l.Steps is null||l.Steps.Count>MaxSteps||(total+=l.Steps.Count)>MaxTotalSteps)
                throw new ApiValidationException("Itinéraire vide ou trop long.");
            var id=BoardPlacement.CanonicalId(l.LinkId);
            var from=BoardPlacement.CanonicalId(l.FromCellId);var to=BoardPlacement.CanonicalId(l.ToCellId);
            if(!ids.Add(id)||from==to||!cells.TryGetValue(from,out var a)||!cells.TryGetValue(to,out var b)||
               !pairs.Add(string.CompareOrdinal(from,to)<0?(from,to):(to,from)))
                throw new ApiValidationException("Liaison dupliquée, boucle ou case inexistante.");
            if(!surfaces[a.SurfaceId].TraversalAllowed||!surfaces[b.SurfaceId].TraversalAllowed)
                throw new ApiValidationException("Les deux surfaces doivent autoriser le déplacement.");
            if((a.SurfaceId==b.SurfaceId)!=(l.Steps.Count==0))
                throw new ApiValidationException("Liaison locale directe ou itinéraire SSS entre deux surfaces requis.");
            var at=a.SurfaceId;
            var visited=new HashSet<string>{at};
            var steps=new List<BoardLinkStep>();
            foreach(var step in l.Steps)
            {
                if(step is null)throw new ApiValidationException("Transition absente.");
                var cid=BoardPlacement.CanonicalId(step.ConnectionId);
                if(!connections.TryGetValue(cid,out var c)||(!c.Bidirectional&&(step.Reverse||l.Bidirectional)))
                    throw new ApiValidationException("Transition SSS inconnue ou sens interdit.");
                var source=BoardPlacement.CanonicalId((step.Reverse?c.To:c.From).SurfaceId);
                var target=BoardPlacement.CanonicalId((step.Reverse?c.From:c.To).SurfaceId);
                if(source!=at||!visited.Add(target)||!surfaces[target].TraversalAllowed)
                    throw new ApiValidationException("Itinéraire SSS discontinu, cyclique ou non traversable.");
                steps.Add(step with{ConnectionId=cid});at=target;
            }
            if(at!=b.SurfaceId)throw new ApiValidationException("L'itinéraire SSS n'atteint pas la surface de destination.");
            links.Add(l with{LinkId=id,FromCellId=from,ToCellId=to,Steps=steps});
        }
        return r with{Network=n with{Links=links}};
    }
    private static bool Size(double value)=>double.IsFinite(value)&&value is >=.05 and <=1000;

    public static IReadOnlyList<BoardLinkPath> Paths(IReadOnlyList<BoardCell> cells,BoardNetworkInput n,StageGeometryManifest manifest)
    {
        var byCell=cells.ToDictionary(c=>c.Placement.CellId);
        var byConnection=manifest.Connections.ToDictionary(c=>BoardPlacement.CanonicalId(c.Id));
        return n.Links.Select(l=>
        {
            var points=new List<StageVector>{byCell[l.FromCellId].Position};
            foreach(var step in l.Steps)
            {
                var c=byConnection[step.ConnectionId];
                points.Add((step.Reverse?c.To:c.From).Position);
                points.Add((step.Reverse?c.From:c.To).Position);
            }
            points.Add(byCell[l.ToCellId].Position);
            return new BoardLinkPath(l.LinkId,points);
        }).ToList();
    }

    private readonly record struct Point(double X,double Y);
    private sealed record Footprint(BoardCell Cell,StageSurface Surface,Point[] Local,StageVector[] World,
        double MinX,double MaxX,double MinY,double MaxY,double MinZ,double MaxZ);
    private static Footprint Foot(BoardCell c,StageSurface s,double defaultDiameter)
    {
        var p=c.Placement;var radius=(p.Diameter??defaultDiameter)/2;
        var local=Enumerable.Range(0,6).Select(i=>
        {
            var a=(p.RotationDegrees+i*60)*Math.PI/180;
            return new Point((p.U-.5)*s.Width+radius*Math.Cos(a),(p.V-.5)*s.Depth+radius*Math.Sin(a));
        }).ToArray();
        var world=local.Select(v=>BoardPlacement.Position(s,.5+v.X/s.Width,.5+v.Y/s.Depth)).ToArray();
        return new(c,s,local,world,world.Min(v=>v.X),world.Max(v=>v.X),world.Min(v=>v.Y),world.Max(v=>v.Y),
            world.Min(v=>v.Z),world.Max(v=>v.Z));
    }
    private static double DotFrom(StageVector p,StageVector center,StageVector axis)
        =>(p.X-center.X)*axis.X+(p.Y-center.Y)*axis.Y+(p.Z-center.Z)*axis.Z;
    private static bool Overlap(Point[] a,Point[] b)
    {
        // Separating-axis theorem, with touching boundaries allowed.
        foreach(var poly in new[]{a,b})for(int i=0;i<poly.Length;i++)
        {
            var p=poly[i];var q=poly[(i+1)%poly.Length];var x=q.Y-p.Y;var y=p.X-q.X;
            var len=Math.Sqrt(x*x+y*y);x/=len;y/=len;
            double A(Point t)=>t.X*x+t.Y*y;
            if(a.Max(A)<=b.Min(A)+Epsilon||b.Max(A)<=a.Min(A)+Epsilon)return false;
        }
        return true;
    }
    private static double PointSegment(Point p,Point a,Point b)
    {
        var dx=b.X-a.X;var dy=b.Y-a.Y;
        var t=Math.Clamp(((p.X-a.X)*dx+(p.Y-a.Y)*dy)/(dx*dx+dy*dy),0,1);
        var x=p.X-a.X-t*dx;var y=p.Y-a.Y-t*dy;
        return Math.Sqrt(x*x+y*y);
    }
    private static double Gap(Point[] a,Point[] b)
    {
        double min=double.PositiveInfinity;
        for(int i=0;i<a.Length;i++)for(int j=0;j<b.Length;j++)
        {
            min=Math.Min(min,PointSegment(a[i],b[j],b[(j+1)%b.Length]));
            min=Math.Min(min,PointSegment(b[j],a[i],a[(i+1)%a.Length]));
        }
        return min;
    }
    private sealed class Findings
    {
        private const int Limit=200;
        private int _omitted;
        public bool Saturated=>_omitted>0;
        private readonly List<BoardIssue> _issues=[];
        public void Add(string code,string message,string? cell=null,string? other=null)
        {
            if(_issues.Count<Limit)_issues.Add(new(code,message,cell,other));else _omitted++;
        }
        public List<BoardIssue> Result()
        {
            if(_omitted>0)_issues.Add(new("MORE","D’autres anomalies existent ; corrigez celles affichées puis relancez le contrôle."));
            return _issues;
        }
    }

    public static BoardNetworkReport Report(IReadOnlyList<BoardCell> cells,BoardNetworkInput n,StageGeometryManifest manifest)
    {
        var surfaces=BoardPlacement.Surfaces(manifest);
        var footprints=cells.Select(c=>Foot(c,surfaces[c.Placement.SurfaceId],n.DefaultDiameter)).ToArray();
        var geometry=new Findings();
        foreach(var f in footprints)
        {
            if(f.Local.Any(v=>Math.Abs(v.X)>f.Surface.Width/2+Epsilon||Math.Abs(v.Y)>f.Surface.Depth/2+Epsilon))
                geometry.Add("OUTSIDE_SURFACE","L'emprise dépasse la surface de placement.",f.Cell.Placement.CellId);
            if(!f.Surface.TraversalAllowed)
                geometry.Add("NON_TRAVERSABLE","La surface de la case n'autorise pas de déplacement.",f.Cell.Placement.CellId);
        }
        // Broad-phase 3D AABB; exact planar tests also across separate coplanar surfaces.
        // Non-coplanar polygon/mesh collision belongs to the SSS spatial validation.
        var spacing=n.MinimumSpacing;
        for(int i=0;i<footprints.Length&&!geometry.Saturated;i++)for(int j=i+1;j<footprints.Length&&!geometry.Saturated;j++)
        {
            var a=footprints[i];var b=footprints[j];
            if(a.MaxX+spacing+Epsilon<b.MinX||b.MaxX+spacing+Epsilon<a.MinX||
               a.MaxY+spacing+Epsilon<b.MinY||b.MaxY+spacing+Epsilon<a.MinY||
               a.MaxZ+spacing+Epsilon<b.MinZ||b.MaxZ+spacing+Epsilon<a.MinZ)continue;
            Point[] other;
            if(a.Surface.Id==b.Surface.Id)other=b.Local;
            else
            {
                var an=a.Surface.Normal;var bn=b.Surface.Normal;
                if(Math.Abs(an.X*bn.X+an.Y*bn.Y+an.Z*bn.Z)<1-Epsilon||
                    b.World.Any(p=>Math.Abs(DotFrom(p,a.Surface.Center,an))>1e-5))continue;
                other=b.World.Select(p=>new Point(DotFrom(p,a.Surface.Center,a.Surface.AxisU),
                    DotFrom(p,a.Surface.Center,a.Surface.AxisV))).ToArray();
            }
            var ca=a.Cell.Placement.CellId;var cb=b.Cell.Placement.CellId;
            if(Overlap(a.Local,other))geometry.Add("OVERLAP","Deux emprises se chevauchent.",ca,cb);
            else if(spacing>0&&Gap(a.Local,other)+Epsilon<spacing)
                geometry.Add("SPACING","Espacement minimal non respecté.",ca,cb);
        }
        var placements=cells.Select(c=>c.Placement).ToArray();
        return new(geometry.Result(),Topology(placements,n,false),Topology(placements,n,true));
    }

    private static IReadOnlyList<BoardIssue> Topology(BoardCellInput[] cells,BoardNetworkInput network,bool quest)
    {
        var issues=new Findings();
        if(cells.Length<2)issues.Add("TOO_FEW_CELLS","Au moins deux cases sont nécessaires.");
        var starts=cells.Where(c=>c.Role=="Start").ToArray();
        var finishes=cells.Where(c=>c.Role=="Finish").ToArray();
        if(starts.Length!=1)issues.Add("START_COUNT","Désigner exactement une case de départ.");
        if(quest&&finishes.Length!=1)issues.Add("FINISH_COUNT","Quest : désigner exactement une case d'arrivée.");
        // Rush interprets a Quest finish marker as a normal reusable case.
        var finish=quest&&finishes.Length==1?finishes[0].CellId:null;
        var outgoing=cells.ToDictionary(c=>c.CellId,_=>new HashSet<string>());
        var incoming=cells.ToDictionary(c=>c.CellId,_=>new HashSet<string>());
        void Edge(string a,string b){outgoing[a].Add(b);incoming[b].Add(a);}
        foreach(var l in network.Links){Edge(l.FromCellId,l.ToCellId);if(l.Bidirectional)Edge(l.ToCellId,l.FromCellId);}
        HashSet<string> Reach(string origin,Dictionary<string,HashSet<string>> graph,string? terminal=null)
        {
            var seen=new HashSet<string>{origin};var queue=new Queue<string>();queue.Enqueue(origin);
            while(queue.TryDequeue(out var a))
            {
                if(a==terminal)continue;
                foreach(var b in graph[a])if(seen.Add(b))queue.Enqueue(b);
            }
            return seen;
        }
        var fromStart=starts.Length==1?Reach(starts[0].CellId,outgoing,finish):null;
        var reverseReach=quest?(finish is null?null:Reach(finish,incoming)):
            (starts.Length==1?Reach(starts[0].CellId,incoming):null);
        foreach(var c in cells)
        {
            var id=c.CellId;
            if(outgoing[id].Count==0&&id!=finish)issues.Add("DEAD_END","Aucune sortie.",id);
            if(incoming[id].Count==0&&c.Role!="Start")issues.Add("NO_ENTRY","Aucune entrée.",id);
            if(fromStart is not null&&!fromStart.Contains(id))issues.Add("UNREACHABLE","Inaccessible depuis le départ.",id);
            if(reverseReach is not null&&!reverseReach.Contains(id))
                issues.Add(quest?"NO_FINISH_PATH":"NO_RETURN",quest?"Aucun chemin vers l'arrivée.":"Aucun chemin vers le départ.",id);
            if(id==finish)continue;
            foreach(var prev in incoming[id])
                if(prev!=finish&&!outgoing[id].Any(next=>next!=prev))
                    issues.Add("FORCED_REVERSE","Après cette entrée, seul le retour immédiat est possible (interdit).",id,prev);
        }
        return issues.Result();
    }
}
