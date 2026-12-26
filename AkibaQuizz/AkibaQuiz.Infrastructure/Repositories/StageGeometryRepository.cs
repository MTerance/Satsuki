using System.Data;
using System.Text.Json;
using AkibaQuiz.Application.Auditing;
using AkibaQuiz.Application.Interfaces;
using AkibaQuiz.Application.Validation;
using AkibaQuiz.Contracts;
using AkibaQuiz.Contracts.Models.Stages;
using AkibaQuiz.Infrastructure.Auditing;
using AkibaQuiz.Infrastructure.Database;
using Dapper;
using Microsoft.Data.Sqlite;

namespace AkibaQuiz.Infrastructure.Repositories;

public sealed class StageGeometryRepository(SqliteConnectionFactory factory) : IStageGeometryRepository
{
    private sealed class Row
    {
        public long Id {get;set;}
        public long IdStage {get;set;}
        public long IdCapture {get;set;}
        public string ProfileId {get;set;}="";
        public long VersionNumber {get;set;}
        public string SurfaceRevision {get;set;}="";
        public string ExportedAtUtc {get;set;}="";
        public string ImportedAtUtc {get;set;}="";
        public int SurfaceCount {get;set;}
        public int ConnectionCount {get;set;}
        public string ManifestJson {get;set;}="";
        public StageGeometrySummary Summary()=>new(Id,IdStage,IdCapture,ProfileId,VersionNumber,
            SurfaceRevision,ExportedAtUtc,ImportedAtUtc,SurfaceCount,ConnectionCount);
    }
    private const string Columns="Id,IdStage,IdCapture,ProfileId,VersionNumber,SurfaceRevision,ExportedAtUtc,ImportedAtUtc,SurfaceCount,ConnectionCount";
    private static string CanonicalId(string id)=>Guid.Parse(id).ToString("D");

    // Invoked only by StageRepository, with the SAME immediate transaction as
    // the capture and PNG import. No nested transaction; audit failure rolls back both.
    internal static async Task<StageGeometryImportResult> ImportAsync(SqliteConnection db,IDbTransaction tx,
        StageCaptureSummary capture,StageGeometryPackage package,AuditActor actor,CancellationToken ct)
    {
        var m=package.Manifest;
        var idStage=capture.IdStage;var idCapture=capture.Id;var profileId=CanonicalId(m.ProfileId);
        var previous=await db.QuerySingleOrDefaultAsync<Row>(new CommandDefinition(
            "SELECT "+Columns+",ManifestJson FROM StageGeometryRevisions WHERE IdStage=@idStage AND ProfileId=@profileId AND SurfaceRevision=@SurfaceRevision",
            new{idStage,profileId,m.SurfaceRevision},tx,cancellationToken:ct));
        if(previous is not null)
        {
            if(previous.IdCapture!=idCapture||StageGeometryReader.RevisionPayload(previous.ManifestJson)!=StageGeometryReader.RevisionPayload(package.ManifestJson))
                throw new ApiConflictException("Révision de géométrie déjà importée avec un contenu divergent.");
            return new(false,previous.Summary());
        }
        var version=await db.ExecuteScalarAsync<long>(new CommandDefinition("""
            SELECT COALESCE(MAX(VersionNumber),0)+1 FROM StageGeometryRevisions WHERE IdStage=@idStage AND ProfileId=@profileId
            """,new{idStage,profileId},tx,cancellationToken:ct));
        var exportedAtUtc=m.ExportedAtUtc.ToString("O");var importedAtUtc=DateTimeOffset.UtcNow.ToString("O");
        var surfaceCount=m.Surfaces.Count;var connectionCount=m.Connections.Count;
        var id=await db.ExecuteScalarAsync<long>(new CommandDefinition("""
            INSERT INTO StageGeometryRevisions(IdStage,IdCapture,ProfileId,VersionNumber,SurfaceRevision,ExportedAtUtc,ImportedAtUtc,
                ManifestJson,SurfaceCount,ConnectionCount)
            VALUES(@idStage,@idCapture,@profileId,@version,@SurfaceRevision,@exportedAtUtc,@importedAtUtc,@ManifestJson,@surfaceCount,@connectionCount);
            SELECT last_insert_rowid();
            """,new{idStage,idCapture,profileId,version,m.SurfaceRevision,exportedAtUtc,importedAtUtc,package.ManifestJson,surfaceCount,connectionCount},tx,cancellationToken:ct));
        foreach(var s in m.Surfaces)
        {
            ct.ThrowIfCancellationRequested();
            await db.ExecuteAsync(new CommandDefinition("""
                INSERT INTO StageGeometrySurfaces(IdGeometry,SurfaceId,Name,Level,PlacementAllowed,TraversalAllowed)
                VALUES(@id,@surfaceId,@Name,@Level,@PlacementAllowed,@TraversalAllowed)
                """,new{id,surfaceId=CanonicalId(s.Id),s.Name,s.Level,s.PlacementAllowed,s.TraversalAllowed},tx,cancellationToken:ct));
        }
        foreach(var c in m.Connections)
        {
            ct.ThrowIfCancellationRequested();
            await db.ExecuteAsync(new CommandDefinition("""
                INSERT INTO StageGeometryConnections(IdGeometry,ConnectionId,Name,Kind,Bidirectional,FromSurfaceId,ToSurfaceId,FromU,FromV,ToU,ToV)
                VALUES(@id,@connectionId,@Name,@Kind,@Bidirectional,@fromSurfaceId,@toSurfaceId,@fromU,@fromV,@toU,@toV)
                """,new{id,connectionId=CanonicalId(c.Id),c.Name,c.Kind,c.Bidirectional,
                fromSurfaceId=CanonicalId(c.From.SurfaceId),toSurfaceId=CanonicalId(c.To.SurfaceId),
                fromU=c.From.U,fromV=c.From.V,toU=c.To.U,toV=c.To.V},tx,cancellationToken:ct));
        }
        await AuditSqlWriter.WriteAsync(db,tx,actor,"StageGeometryRevision",id,"Create",ct,
            JsonSerializer.Serialize(new{newRevision=version,idStage,idCapture,profileId,m.SurfaceRevision,surfaceCount,connectionCount}));
        return new(true,new StageGeometrySummary(id,idStage,idCapture,profileId,version,m.SurfaceRevision,
            exportedAtUtc,importedAtUtc,surfaceCount,connectionCount));
    }

    public async Task<StageGeometryPage?> HistoryAsync(long captureId,int page,int pageSize,CancellationToken ct)
    {
        StagePackageReader.ValidatePage(page,pageSize);
        await using var db=await factory.OpenReadOnlyAsync(ct);
        using var tx=db.BeginTransaction(deferred:true);
        if(await db.ExecuteScalarAsync<long>(new CommandDefinition("SELECT count(*) FROM StageCaptures WHERE Id=@captureId",new{captureId},tx,cancellationToken:ct))==0)
            return null;
        var total=await db.ExecuteScalarAsync<long>(new CommandDefinition("SELECT count(*) FROM StageGeometryRevisions WHERE IdCapture=@captureId",new{captureId},tx,cancellationToken:ct));
        var rows=await db.QueryAsync<Row>(new CommandDefinition("SELECT "+Columns+" FROM StageGeometryRevisions WHERE IdCapture=@captureId ORDER BY Id DESC LIMIT @pageSize OFFSET @offset",
            new{captureId,pageSize,offset=((long)page-1)*pageSize},tx,cancellationToken:ct));
        var result=new StageGeometryPage(captureId,rows.Select(x=>x.Summary()).ToList(),total,page,pageSize);
        tx.Commit();return result;
    }
    public async Task<StageGeometryFile?> GetFileAsync(long id,CancellationToken ct)
    {
        await using var db=await factory.OpenReadOnlyAsync(ct);
        var row=await db.QuerySingleOrDefaultAsync<Row>(new CommandDefinition(
            "SELECT "+Columns+",ManifestJson FROM StageGeometryRevisions WHERE Id=@id",new{id},cancellationToken:ct));
        return row is null?null:new(new StageGeometryDetail(row.Summary(),StageGeometryReader.Deserialize(row.ManifestJson)),row.ManifestJson);
    }
}
