using System.Data;
using System.Text.Json;
using AkibaQuiz.Application.Auditing;
using AkibaQuiz.Application.Interfaces;
using AkibaQuiz.Contracts;
using AkibaQuiz.Contracts.Models.Boards;
using AkibaQuiz.Infrastructure.Auditing;
using AkibaQuiz.Infrastructure.Database;
using Dapper;
using Microsoft.Data.Sqlite;

namespace AkibaQuiz.Infrastructure.Repositories;

public sealed class BoardLayoutRepository(SqliteConnectionFactory factory) : IBoardLayoutRepository
{
    private const string SelectSummary="""
        SELECT b.Id,b.IdGeometry,g.IdCapture,c.Name AS StageName,g.VersionNumber AS GeometryVersion,
            b.Name,b.Revision,b.CreatedAtUtc,b.UpdatedAtUtc,b.DefaultDiameter,b.MinimumSpacing,
            (SELECT count(*) FROM BoardLayoutCells p WHERE p.IdBoard=b.Id) AS CellCount
        FROM BoardLayouts b JOIN StageGeometryRevisions g ON g.Id=b.IdGeometry
        JOIN StageCaptures c ON c.Id=g.IdCapture
        """;
    private sealed class Row
    {
        public long Id {get;set;} public long IdGeometry {get;set;} public long IdCapture {get;set;}
        public string StageName {get;set;}="";public long GeometryVersion {get;set;}
        public string Name {get;set;}=""; public long Revision {get;set;}
        public string CreatedAtUtc {get;set;}="";public string UpdatedAtUtc {get;set;}="";
        public int CellCount {get;set;} public double DefaultDiameter {get;set;} public double MinimumSpacing {get;set;}
        public BoardLayoutSummary Model()=>new(Id,IdGeometry,IdCapture,StageName,GeometryVersion,Name,Revision,CreatedAtUtc,UpdatedAtUtc,CellCount);
    }
    private sealed class LinkRow
    {
        public string LinkId {get;set;}="";
        public string FromCellId {get;set;}="";
        public string ToCellId {get;set;}="";
        public bool Bidirectional {get;set;}
    }
    private sealed class StepRow
    {
        public string LinkId {get;set;}="";
        public string ConnectionId {get;set;}="";
        public bool Reverse {get;set;}
    }
    private static CommandDefinition Cmd(string sql,object? args,IDbTransaction tx,CancellationToken ct)
        =>new(sql,args,tx,cancellationToken:ct);
    internal static async Task<BoardLayoutStorage?> ReadAsync(SqliteConnection db,IDbTransaction tx,long id,CancellationToken ct)
    {
        var row=await db.QuerySingleOrDefaultAsync<Row>(Cmd(SelectSummary+" WHERE b.Id=@id",new{id},tx,ct));
        if(row is null)return null;
        var cells=await db.QueryAsync<BoardCellInput>(Cmd("""
            SELECT CellId,SurfaceId,U,V,RotationDegrees,Label,Diameter,Role FROM BoardLayoutCells WHERE IdBoard=@id ORDER BY CellId
            """,new{id},tx,ct));
        var grids=await db.QueryAsync<BoardSurfaceGrid>(Cmd("""
            SELECT SurfaceId,Snap,Step FROM BoardLayoutGrids WHERE IdBoard=@id ORDER BY SurfaceId
            """,new{id},tx,ct));
        var links=await db.QueryAsync<LinkRow>(Cmd("""
            SELECT LinkId,FromCellId,ToCellId,Bidirectional FROM BoardLayoutLinks WHERE IdBoard=@id ORDER BY LinkId
            """,new{id},tx,ct));
        var steps=await db.QueryAsync<StepRow>(Cmd("""
            SELECT LinkId,ConnectionId,Reverse FROM BoardLayoutLinkSteps WHERE IdBoard=@id ORDER BY LinkId,Position
            """,new{id},tx,ct));
        var byLink=steps.ToLookup(s=>s.LinkId);
        return new(row.Model(),cells.ToList(),grids.ToList())
        {
            Network=new()
            {
                DefaultDiameter=row.DefaultDiameter,MinimumSpacing=row.MinimumSpacing,
                Links=links.Select(l=>new BoardLinkInput{LinkId=l.LinkId,FromCellId=l.FromCellId,ToCellId=l.ToCellId,
                    Bidirectional=l.Bidirectional,Steps=byLink[l.LinkId].Select(s=>new BoardLinkStep{ConnectionId=s.ConnectionId,Reverse=s.Reverse}).ToList()}).ToList()
            }
        };
    }
    public async Task<BoardLayoutPage> SearchAsync(int page,int pageSize,CancellationToken ct)
    {
        await using var db=await factory.OpenReadOnlyAsync(ct);using var tx=db.BeginTransaction(deferred:true);
        var total=await db.ExecuteScalarAsync<long>(Cmd("SELECT count(*) FROM BoardLayouts",null,tx,ct));
        var rows=await db.QueryAsync<Row>(Cmd(SelectSummary+" ORDER BY b.Id DESC LIMIT @pageSize OFFSET @offset",
            new{pageSize,offset=((long)page-1)*pageSize},tx,ct));
        tx.Commit();return new(rows.Select(r=>r.Model()).ToList(),total,page,pageSize);
    }
    public async Task<BoardLayoutStorage?> GetAsync(long id,CancellationToken ct)
    {
        await using var db=await factory.OpenReadOnlyAsync(ct);using var tx=db.BeginTransaction(deferred:true);
        var result=await ReadAsync(db,tx,id,ct);tx.Commit();return result;
    }
    public async Task<long> CreateAsync(CreateBoardLayoutRequest request,AuditActor actor,CancellationToken ct)
    {
        await using var db=await factory.OpenAsync(ct);using var tx=db.BeginTransaction(deferred:false);
        var now=DateTimeOffset.UtcNow.ToString("O");
        var id=await db.ExecuteScalarAsync<long>(Cmd("""
            INSERT INTO BoardLayouts(IdGeometry,Name,Revision,CreatedAtUtc,UpdatedAtUtc)
            VALUES(@IdGeometry,@Name,1,@now,@now); SELECT last_insert_rowid();
            """,new{request.IdGeometry,request.Name,now},tx,ct));
        await AuditSqlWriter.WriteAsync(db,tx,actor,"BoardLayout",id,"Create",ct,
            JsonSerializer.Serialize(new{newRevision=1,request.IdGeometry,newName=request.Name}));
        tx.Commit();return id;
    }
    public async Task<BoardLayoutStorage> SaveAsync(long id,long geometryId,SaveBoardLayoutRequest request,AuditActor actor,CancellationToken ct)
    {
        await using var db=await factory.OpenAsync(ct);using var tx=db.BeginTransaction(deferred:false);
        var now=DateTimeOffset.UtcNow.ToString("O");
        var network=request.Network??new BoardNetworkInput();
        var changed=await db.ExecuteAsync(Cmd("""
            UPDATE BoardLayouts SET Name=@Name,Revision=Revision+1,UpdatedAtUtc=@now,DefaultDiameter=@DefaultDiameter,MinimumSpacing=@MinimumSpacing
            WHERE Id=@id AND IdGeometry=@geometryId AND Revision=@ExpectedRevision
            """,new{id,geometryId,request.Name,request.ExpectedRevision,now,network.DefaultDiameter,network.MinimumSpacing},tx,ct));
        if(changed!=1)throw new ApiConflictException("Révision obsolète ou plateau introuvable.");
        await db.ExecuteAsync(Cmd("DELETE FROM BoardLayoutLinks WHERE IdBoard=@id; DELETE FROM BoardLayoutCells WHERE IdBoard=@id; DELETE FROM BoardLayoutGrids WHERE IdBoard=@id;",new{id},tx,ct));
        foreach(var c in request.Cells)
        {
            ct.ThrowIfCancellationRequested();
            await db.ExecuteAsync(Cmd("""
                INSERT INTO BoardLayoutCells(IdBoard,IdGeometry,CellId,SurfaceId,U,V,RotationDegrees,Label,Diameter,Role)
                VALUES(@id,@geometryId,@CellId,@SurfaceId,@U,@V,@RotationDegrees,@Label,@Diameter,@Role)
                """,new{id,geometryId,c.CellId,c.SurfaceId,c.U,c.V,c.RotationDegrees,c.Label,c.Diameter,c.Role},tx,ct));
        }
        foreach(var g in request.Grids)
        {
            await db.ExecuteAsync(Cmd("""
                INSERT INTO BoardLayoutGrids(IdBoard,IdGeometry,SurfaceId,Snap,Step)
                VALUES(@id,@geometryId,@SurfaceId,@Snap,@Step)
                """,new{id,geometryId,g.SurfaceId,g.Snap,g.Step},tx,ct));
        }
        foreach(var link in network.Links)
        {
            await db.ExecuteAsync(Cmd("""
                INSERT INTO BoardLayoutLinks(IdBoard,IdGeometry,LinkId,FromCellId,ToCellId,Bidirectional)
                VALUES(@id,@geometryId,@LinkId,@FromCellId,@ToCellId,@Bidirectional)
                """,new{id,geometryId,link.LinkId,link.FromCellId,link.ToCellId,link.Bidirectional},tx,ct));
            int position=0;
            foreach(var step in link.Steps)
                await db.ExecuteAsync(Cmd("""
                    INSERT INTO BoardLayoutLinkSteps(IdBoard,IdGeometry,LinkId,Position,ConnectionId,Reverse)
                    VALUES(@id,@geometryId,@LinkId,@position,@ConnectionId,@Reverse)
                    """,new{id,geometryId,link.LinkId,position=++position,step.ConnectionId,step.Reverse},tx,ct));
        }
        await AuditSqlWriter.WriteAsync(db,tx,actor,"BoardLayout",id,"Update",ct,
            JsonSerializer.Serialize(new{oldRevision=request.ExpectedRevision,newRevision=request.ExpectedRevision+1,
                cellCount=request.Cells.Count,gridCount=request.Grids.Count,linkCount=network.Links.Count,network.DefaultDiameter,network.MinimumSpacing}));
        var result=(await ReadAsync(db,tx,id,ct))!;
        tx.Commit();return result;
    }
}
