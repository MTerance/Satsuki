using AkibaQuiz.Application.Interfaces;
using AkibaQuiz.Application.Validation;
using AkibaQuiz.Contracts;
using AkibaQuiz.Contracts.Models.Boards;
using AkibaQuiz.Contracts.Models.Stages;

namespace AkibaQuiz.Application.Services;

public sealed class BoardLayoutService(IBoardLayoutRepository repository,IStageGeometryService geometry,
    IStageService stages,IAuditActorProvider actor) : IBoardLayoutService
{
    private static void Id(long id)
    {
        if(id<=0)throw new ApiValidationException("Identifiant positif obligatoire.");
    }
    public Task<BoardLayoutPage> SearchAsync(int page,int pageSize,CancellationToken ct)
    {
        StagePackageReader.ValidatePage(page,pageSize);
        return repository.SearchAsync(page,pageSize,ct);
    }
    private async Task<BoardLayoutEditor> EditorAsync(BoardLayoutStorage storage,StageGeometryDetail g,CancellationToken ct)
    {
        var capture=await stages.GetCaptureAsync(g.Geometry.IdCapture,ct)
            ?? throw new ApiConflictException("Capture de référence absente.");
        var surfaces=BoardPlacement.Surfaces(g.Manifest);
        var cells=storage.Cells.Select(c=>new BoardCell(c,BoardPlacement.Position(surfaces[c.SurfaceId],c.U,c.V))).ToList();
        return new(new BoardLayoutDraft(storage.Board,cells,storage.Grids)
        {
            Network=storage.Network,
            Paths=BoardNetwork.Paths(cells,storage.Network,g.Manifest),
            Validation=BoardNetwork.Report(cells,storage.Network,g.Manifest)
        },g,capture);
    }
    public async Task<BoardLayoutEditor?> GetAsync(long id,CancellationToken ct)
    {
        Id(id);var storage=await repository.GetAsync(id,ct);
        if(storage is null)return null;
        var g=await geometry.GetAsync(storage.Board.IdGeometry,ct)
            ?? throw new ApiConflictException("Géométrie de référence absente.");
        return await EditorAsync(storage,g,ct);
    }
    public async Task<BoardLayoutEditor> CreateAsync(CreateBoardLayoutRequest request,CancellationToken ct)
    {
        Id(request.IdGeometry);
        var g=await geometry.GetAsync(request.IdGeometry,ct)??throw new KeyNotFoundException("Géométrie introuvable.");
        if(!g.Manifest.Surfaces.Any(s=>s.PlacementAllowed))
            throw new ApiValidationException("Cette géométrie ne contient aucune surface de placement.");
        var id=await repository.CreateAsync(request with {Name=BoardPlacement.Name(request.Name)},actor.GetCurrent(),ct);
        return (await GetAsync(id,ct))!;
    }
    public async Task<BoardLayoutEditor> SaveAsync(long id,SaveBoardLayoutRequest request,CancellationToken ct)
    {
        Id(id);
        if(request.ExpectedRevision<=0)throw new ApiValidationException("Révision de brouillon obligatoire.");
        var current=await repository.GetAsync(id,ct)??throw new KeyNotFoundException("Plateau introuvable.");
        if(current.Board.Revision!=request.ExpectedRevision)throw new ApiConflictException("Le brouillon a changé. Rechargez la dernière révision.");
        var g=await geometry.GetAsync(current.Board.IdGeometry,ct)??throw new ApiConflictException("Géométrie absente.");
        var validated=BoardNetwork.Validate(BoardPlacement.Validate(request,g.Manifest),current,g.Manifest);
        var saved=await repository.SaveAsync(id,g.Geometry.Id,validated,actor.GetCurrent(),ct);
        return await EditorAsync(saved,g,ct);
    }
}
