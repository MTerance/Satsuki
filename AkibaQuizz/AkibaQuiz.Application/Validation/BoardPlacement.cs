using AkibaQuiz.Contracts;
using AkibaQuiz.Contracts.Models.Boards;
using AkibaQuiz.Contracts.Models.Stages;

namespace AkibaQuiz.Application.Validation;

public static class BoardPlacement
{
    public const int MaxCells=2000;
    public const int MaxGrids=2000;
    public const int MaxRequestBytes=2*1024*1024;
    public static string CanonicalId(string? value)
    {
        if(!Guid.TryParseExact(value,"D",out var id)||id==Guid.Empty)
            throw new ApiValidationException("Identifiant UUID invalide.");
        return id.ToString("D");
    }
    public static string Name(string? value)
    {
        var name=value?.Trim()??"";
        if(name.Length is <1 or >120||name.Any(char.IsControl))
            throw new ApiValidationException("Nom obligatoire (1 à 120 caractères).");
        return name;
    }
    public static Dictionary<string,StageSurface> Surfaces(StageGeometryManifest manifest)
        =>manifest.Surfaces.ToDictionary(s=>CanonicalId(s.Id),StringComparer.Ordinal);
    public static StageVector Position(StageSurface s,double u,double v)
    {
        var a=(u-.5)*s.Width;var b=(v-.5)*s.Depth;
        return new StageVector{X=s.Center.X+s.AxisU.X*a+s.AxisV.X*b,
            Y=s.Center.Y+s.AxisU.Y*a+s.AxisV.Y*b,Z=s.Center.Z+s.AxisU.Z*a+s.AxisV.Z*b};
    }
    public static SaveBoardLayoutRequest Validate(SaveBoardLayoutRequest r,StageGeometryManifest manifest)
    {
        if(r.ExpectedRevision<=0)throw new ApiValidationException("Révision de brouillon obligatoire.");
        if(r.Cells is null||r.Cells.Count>MaxCells||r.Grids is null||r.Grids.Count>MaxGrids)
            throw new ApiValidationException("Liste de cases ou de grilles invalide.");
        var surfaces=Surfaces(manifest);var ids=new HashSet<string>();var gridIds=new HashSet<string>();
        var cells=new List<BoardCellInput>();var grids=new List<BoardSurfaceGrid>();
        foreach(var c in r.Cells)
        {
            if(c is null)throw new ApiValidationException("Case vide.");
            var id=CanonicalId(c.CellId);var sid=CanonicalId(c.SurfaceId);
            if(!ids.Add(id))throw new ApiValidationException("Identifiant de case dupliqué.");
            if(!surfaces.TryGetValue(sid,out var s)||!s.PlacementAllowed)
                throw new ApiValidationException("Surface inconnue ou interdite au placement.");
            if(!double.IsFinite(c.U)||!double.IsFinite(c.V)||c.U is <0 or >1||c.V is <0 or >1||
                !double.IsFinite(c.RotationDegrees)||c.RotationDegrees is <0 or >=360)
                throw new ApiValidationException("Coordonnées locales ou rotation invalides.");
            var label=c.Label?.Trim()??"";
            if(label.Length>80||label.Any(char.IsControl))throw new ApiValidationException("Libellé de case invalide.");
            cells.Add(c with {CellId=id,SurfaceId=sid,Label=label});
        }
        foreach(var g in r.Grids)
        {
            if(g is null)throw new ApiValidationException("Grille vide.");
            var sid=CanonicalId(g.SurfaceId);
            if(!gridIds.Add(sid)||!surfaces.TryGetValue(sid,out var s)||!s.PlacementAllowed||
                !double.IsFinite(g.Step)||g.Step is <.05 or >1000)
                throw new ApiValidationException("Grille locale invalide.");
            grids.Add(g with {SurfaceId=sid});
        }
        return r with {Name=Name(r.Name),Cells=cells,Grids=grids};
    }
}
