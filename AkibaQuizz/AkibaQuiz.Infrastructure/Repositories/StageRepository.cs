using System.Data;
using System.Security.Cryptography;
using System.Text.Json;
using AkibaQuiz.Application.Interfaces;
using AkibaQuiz.Application.Validation;
using AkibaQuiz.Contracts;
using AkibaQuiz.Contracts.Models.Stages;
using AkibaQuiz.Infrastructure.Auditing;
using AkibaQuiz.Infrastructure.Database;
using Dapper;
using Microsoft.Data.Sqlite;

namespace AkibaQuiz.Infrastructure.Repositories;

public sealed class StageRepository(SqliteConnectionFactory factory, IAuditActorProvider actorProvider)
    : IStageRepository
{
    private sealed class CaptureRow
    {
        public long Id { get; set; }
        public long IdStage { get; set; }
        public long VersionNumber { get; set; }
        public string StageId { get; set; } = "";
        public string Name { get; set; } = "";
        public string ScenePath { get; set; } = "";
        public string CaptureRevision { get; set; } = "";
        public string ExportedAtUtc { get; set; } = "";
        public string ImportedAtUtc { get; set; } = "";
        public int WidthPx { get; set; }
        public int HeightPx { get; set; }
        public string ImageSha256 { get; set; } = "";
        public string ManifestJson { get; set; } = "";
        public string SemanticSha256 { get; set; } = "";
        public long CaptureCount { get; set; }
        public StageCaptureSummary Summary() => new(Id, IdStage, VersionNumber, StageId, Name, ScenePath,
            CaptureRevision, ExportedAtUtc, ImportedAtUtc, WidthPx, HeightPx, ImageSha256);
        public StageCaptureDetail Detail() => new(Summary(), StagePackageReader.Deserialize(ManifestJson));
    }

    private const string Columns = """
        c.Id,c.IdStage,c.VersionNumber,s.StageId,c.Name,c.ScenePath,c.CaptureRevision,
        c.ExportedAtUtc,c.ImportedAtUtc,i.WidthPx,i.HeightPx,c.ImageSha256
        """;
    private const string Joins = """
        FROM StageCaptures c JOIN StageDecorations s ON s.Id=c.IdStage
        JOIN StageMapImages i ON i.Sha256=c.ImageSha256
        """;
    private const string LastFilter = """
        WHERE c.VersionNumber=(SELECT MAX(x.VersionNumber) FROM StageCaptures x WHERE x.IdStage=c.IdStage)
        AND (@text='' OR instr(lower(c.Name),lower(@text))>0 OR instr(s.StageId,@text)>0
            OR instr(lower(c.ScenePath),lower(@text))>0)
        """;

    public async Task<StagePage> SearchAsync(StageSearchQuery query, CancellationToken ct)
    {
        StagePackageReader.ValidatePage(query.Page, query.PageSize);
        var p = new { text = query.Text?.Trim() ?? "", size = query.PageSize,
            offset = ((long)query.Page - 1) * query.PageSize };
        await using var db = await factory.OpenReadOnlyAsync(ct);
        using var tx = db.BeginTransaction(deferred:true);
        var count = await db.ExecuteScalarAsync<long>(new CommandDefinition(
            "SELECT count(*) " + Joins + " " + LastFilter, p, tx, cancellationToken:ct));
        var rows = await db.QueryAsync<CaptureRow>(new CommandDefinition(
            "SELECT " + Columns + ",(SELECT count(*) FROM StageCaptures x WHERE x.IdStage=c.IdStage) CaptureCount "
            + Joins + " " + LastFilter + " ORDER BY c.Name COLLATE NOCASE,s.Id LIMIT @size OFFSET @offset",
            p, tx, cancellationToken:ct));
        var items = rows.Select(r => new StageSummary(r.IdStage,r.StageId,r.CaptureCount,r.Summary())).ToList();
        tx.Commit();
        return new StagePage(items,count,query.Page,query.PageSize);
    }

    public async Task<StageHistoryPage?> HistoryAsync(long stageId, int page, int pageSize, CancellationToken ct)
    {
        StagePackageReader.ValidatePage(page,pageSize);
        await using var db = await factory.OpenReadOnlyAsync(ct);
        using var tx = db.BeginTransaction(deferred:true);
        var external = await db.ExecuteScalarAsync<string?>(new CommandDefinition(
            "SELECT StageId FROM StageDecorations WHERE Id=@stageId",new {stageId},tx,cancellationToken:ct));
        if (external is null) return null;
        var count = await db.ExecuteScalarAsync<long>(new CommandDefinition(
            "SELECT count(*) FROM StageCaptures WHERE IdStage=@stageId",new {stageId},tx,cancellationToken:ct));
        var rows = await db.QueryAsync<CaptureRow>(new CommandDefinition(
            "SELECT " + Columns + " " + Joins
            + " WHERE c.IdStage=@stageId ORDER BY c.VersionNumber DESC LIMIT @pageSize OFFSET @offset",
            new {stageId,pageSize,offset=((long)page-1)*pageSize},tx,cancellationToken:ct));
        var items = rows.Select(r=>r.Summary()).ToList();
        tx.Commit();
        return new StageHistoryPage(stageId,external,items,count,page,pageSize);
    }

    private static Task<CaptureRow?> CaptureAsync(SqliteConnection db, IDbTransaction? tx, long id, CancellationToken ct)
        => db.QuerySingleOrDefaultAsync<CaptureRow>(new CommandDefinition(
            "SELECT " + Columns + ",c.ManifestJson,c.SemanticSha256 " + Joins + " WHERE c.Id=@id",
            new {id},tx,cancellationToken:ct));

    public async Task<StageCaptureDetail?> GetCaptureAsync(long captureId, CancellationToken ct)
    {
        await using var db = await factory.OpenReadOnlyAsync(ct);
        return (await CaptureAsync(db,null,captureId,ct))?.Detail();
    }

    public async Task<StageCaptureFile?> GetFileAsync(long captureId, CancellationToken ct)
    {
        await using var db = await factory.OpenReadOnlyAsync(ct);
        using var tx = db.BeginTransaction(deferred:true);
        var capture = await CaptureAsync(db,tx,captureId,ct);
        if (capture is null) return null;
        var png = await db.ExecuteScalarAsync<byte[]>(new CommandDefinition(
            "SELECT Png FROM StageMapImages WHERE Sha256=@ImageSha256",new {capture.ImageSha256},tx,cancellationToken:ct));
        if (png is null || !Convert.ToHexString(SHA256.HashData(png)).Equals(capture.ImageSha256,StringComparison.OrdinalIgnoreCase))
            throw new ApiConflictException("Le fichier PNG conservé ne correspond plus à son empreinte.");
        var file = new StageCaptureFile(capture.Detail(),png);
        tx.Commit();
        return file;
    }

    public async Task<StageImportResult> ImportAsync(StagePackage package, CancellationToken ct)
    {
        var m = package.Manifest;
        var now = DateTimeOffset.UtcNow.ToString("O");
        await using var db = await factory.OpenAsync(ct);
        using var tx = db.BeginTransaction(deferred:false);
        // No UPSERT overwrite. CaptureRevision is a source identity scoped to a Godot UID.
        var idStage = await db.ExecuteScalarAsync<long?>(new CommandDefinition(
            "SELECT Id FROM StageDecorations WHERE StageId=@StageId",new {m.StageId},tx,cancellationToken:ct));
        if (idStage is null)
        {
            idStage = await db.ExecuteScalarAsync<long>(new CommandDefinition("""
                INSERT INTO StageDecorations(StageId,CreatedAtUtc) VALUES(@StageId,@now);
                SELECT last_insert_rowid();
                """,new {m.StageId,now},tx,cancellationToken:ct));
        }
        var previous = await db.QuerySingleOrDefaultAsync<CaptureRow>(new CommandDefinition(
            "SELECT " + Columns + ",c.ManifestJson,c.SemanticSha256 " + Joins
            + " WHERE c.IdStage=@idStage AND c.CaptureRevision=@CaptureRevision",
            new {idStage,m.CaptureRevision},tx,cancellationToken:ct));
        if (previous is not null)
        {
            if (previous.SemanticSha256 != package.SemanticSha256)
                throw new ApiConflictException("Cette révision SSS existe avec un autre contenu. Aucun écrasement effectué.");
            // The retained image must still be identical before attaching a new revision.
            if (package.Geometry is not null)
            {
                var png=await db.ExecuteScalarAsync<byte[]>(new CommandDefinition(
                    "SELECT Png FROM StageMapImages WHERE Sha256=@ImageSha256",new {previous.ImageSha256},tx,cancellationToken:ct));
                if(png is null||!png.AsSpan().SequenceEqual(package.Png))
                    throw new ApiConflictException("Le PNG conservé ne correspond plus à la capture.");
            }
            var detail = previous.Detail();
            var geometry = package.Geometry is null ? null : await StageGeometryRepository.ImportAsync(
                db,tx,detail.Capture,package.Geometry,actorProvider.GetCurrent(),ct);
            tx.Commit();
            return new StageImportResult(geometry?.Created==true,detail) { Geometry=geometry };
        }

        // Deduplicate exact PNGs by SHA-256. Still verify the existing binary for integrity.
        var existing = await db.ExecuteScalarAsync<byte[]>(new CommandDefinition(
            "SELECT Png FROM StageMapImages WHERE Sha256=@ImageSha256",new {m.Map.ImageSha256},tx,cancellationToken:ct));
        if (existing is null)
        {
            await db.ExecuteAsync(new CommandDefinition("""
                INSERT INTO StageMapImages(Sha256,WidthPx,HeightPx,Png)
                VALUES(@ImageSha256,@WidthPx,@HeightPx,@Png)
                """,new {m.Map.ImageSha256,m.Map.WidthPx,m.Map.HeightPx,package.Png},tx,cancellationToken:ct));
        }
        else if (!existing.AsSpan().SequenceEqual(package.Png))
            throw new ApiConflictException("Collision ou corruption de l'image conservée.");

        var version = await db.ExecuteScalarAsync<long>(new CommandDefinition(
            "SELECT COALESCE(MAX(VersionNumber),0)+1 FROM StageCaptures WHERE IdStage=@idStage",
            new {idStage},tx,cancellationToken:ct));
        var captureId = await db.ExecuteScalarAsync<long>(new CommandDefinition("""
            INSERT INTO StageCaptures(IdStage,VersionNumber,CaptureRevision,Name,ScenePath,ExportedAtUtc,
                ImportedAtUtc,ImageSha256,SemanticSha256,ManifestJson)
            VALUES(@idStage,@version,@CaptureRevision,@Name,@ScenePath,@exported,@now,
                @ImageSha256,@SemanticSha256,@ManifestJson);
            SELECT last_insert_rowid();
            """,new {idStage,version,m.CaptureRevision,m.Name,m.ScenePath,
                exported=m.ExportedAtUtc.ToString("O"),now,m.Map.ImageSha256,
                package.SemanticSha256,package.ManifestJson},tx,cancellationToken:ct));
        var actor = actorProvider.GetCurrent();
        var result = (await CaptureAsync(db,tx,captureId,ct)
            ?? throw new InvalidOperationException("Capture introuvable après insertion.")).Detail();
        await AuditSqlWriter.WriteAsync(db,tx,actor,"StageCapture",captureId,"Create",ct,
            JsonSerializer.Serialize(new {newName=m.Name,newRevision=version,
                stageId=m.StageId,captureRevision=m.CaptureRevision,imageSha256=m.Map.ImageSha256}));
        var importedGeometry = package.Geometry is null ? null : await StageGeometryRepository.ImportAsync(
            db,tx,result.Capture,package.Geometry,actor,ct);
        tx.Commit();
        return new StageImportResult(true,result) { Geometry=importedGeometry };
    }
}
