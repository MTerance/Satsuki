using System.Data;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using AkibaQuiz.Application.Interfaces;
using AkibaQuiz.Application.Interfaces.Media;
using AkibaQuiz.Contracts;
using AkibaQuiz.Contracts.Models.Publications;
using AkibaQuiz.Infrastructure.Auditing;
using AkibaQuiz.Infrastructure.Database;
using Dapper;
using Microsoft.Data.Sqlite;

namespace AkibaQuiz.Infrastructure.Repositories;

public sealed class GamePublicationRepository(SqliteConnectionFactory factory,IMediaStorageProvider media,IAuditActorProvider actorProvider)
    : IGamePublicationService
{
    private sealed class Row
    {
        public long GameId{get;set;}public long Version{get;set;}public string Name{get;set;}="";
        public string ModeTag{get;set;}="";public long GameRevision{get;set;}
        public string SnapshotSha256{get;set;}="";public string PublishedAtUtc{get;set;}="";
        public int AssetCount{get;set;}public long AssetBytes{get;set;}
        public string SnapshotJson{get;set;}="";
        public PublishedGameInfo Info()=>new(GameId,Version,Name,ModeTag,GameRevision,SnapshotSha256,PublishedAtUtc,AssetCount,AssetBytes);
    }
    private sealed class BlobRow
    {public string Sha256{get;set;}="";public byte[] Bytes{get;set;}=[];public long SizeBytes{get;set;}}
    private const string Columns="GameId,Version,Name,ModeTag,GameRevision,SnapshotSha256,PublishedAtUtc,AssetCount,AssetBytes";
    private static CommandDefinition Cmd(string sql,object? args,IDbTransaction tx,CancellationToken ct)
        =>new(sql,args,tx,cancellationToken:ct);
    private static void Id(long gameId,long version=1)
    {if(gameId<=0||version<=0)throw new ApiValidationException("Identifiant ou version invalide.");}
    private static async Task<PublishedGameInfo?> Latest(SqliteConnection db,IDbTransaction tx,long gameId,CancellationToken ct)
        =>(await db.QuerySingleOrDefaultAsync<Row>(Cmd("SELECT "+Columns+" FROM PublishedGameVersions WHERE GameId=@gameId ORDER BY Version DESC LIMIT 1",new{gameId},tx,ct)))?.Info();

    public async Task<GamePublicationReport?> ValidateAsync(long gameId,CancellationToken ct)
    {
        Id(gameId);
        await using var db=await factory.OpenReadOnlyAsync(ct);
        using var tx=db.BeginTransaction(deferred:true);
        var latest=await Latest(db,tx,gameId,ct);
        var candidate=await new PublicationCandidateBuilder(db,tx,media,ct,false).BuildAsync(gameId,latest);
        tx.Commit();return candidate?.Report;
    }

    public async Task<PublishGameResult> PublishAsync(long gameId,PublishGameRequest request,CancellationToken ct)
    {
        Id(gameId);
        if(request is null||request.ExpectedFingerprint is not {Length:64}||
            !Regex.IsMatch(request.ExpectedFingerprint,@"\A[0-9a-f]{64}\z",RegexOptions.CultureInvariant))
            throw new ApiValidationException("Empreinte de validation requise (SHA-256).");
        // SQLite writer transaction protects all editable DB references while recompiling.
        // Orchard originals are copied and hashed, never resolved again after publication.
        await using var db=await factory.OpenAsync(ct);
        using var tx=db.BeginTransaction(deferred:false);
        var latest=await Latest(db,tx,gameId,ct);
        var candidate=await new PublicationCandidateBuilder(db,tx,media,ct,true).BuildAsync(gameId,latest)
            ??throw new KeyNotFoundException("Jeu introuvable.");
        var report=candidate.Report;
        if(!report.CanPublish)
            throw new ApiConflictException("Publication bloquée. Relancer la validation : "+
                string.Join(" ",report.Issues.Where(x=>x.Severity=="Error").Take(4).Select(x=>x.Message)));
        if(report.Fingerprint!=request.ExpectedFingerprint)
            throw new ApiConflictException("Le contenu a changé depuis la validation (jeu, références ou fichiers). Relancer le contrôle.");
        if(latest is not null&&latest.SnapshotSha256==report.Fingerprint)
        {tx.Commit();return new(false,latest);}
        long version=checked((latest?.Version??0)+1);
        var now=DateTimeOffset.UtcNow.ToString("O");
        foreach(var asset in candidate.Assets)
        {
            ct.ThrowIfCancellationRequested();
            var bytes=candidate.Blobs[asset.Sha256];
            await db.ExecuteAsync(Cmd("""
                INSERT INTO PublishedAssetBlobs(Sha256,SizeBytes,Bytes) VALUES(@sha,@size,@bytes)
                ON CONFLICT(Sha256) DO NOTHING
                """,new{sha=asset.Sha256,size=asset.SizeBytes,bytes},tx,ct));
            // Never reuse a damaged or mismatching existing blob.
            var stored=await db.QuerySingleAsync<BlobRow>(Cmd("SELECT Sha256,SizeBytes,Bytes FROM PublishedAssetBlobs WHERE Sha256=@sha",
                new{sha=asset.Sha256},tx,ct));
            if(stored.SizeBytes!=asset.SizeBytes||!stored.Bytes.AsSpan().SequenceEqual(bytes))
                throw new ApiConflictException("Un média historique ne correspond plus à son empreinte. Publication interrompue.");
            await db.ExecuteAsync(Cmd("""
                INSERT INTO PublishedGameAssets(GameId,Version,AssetKey,Sha256) VALUES(@gameId,@version,@key,@sha)
                """,new{gameId,version,key=asset.Key,sha=asset.Sha256},tx,ct));
        }
        await db.ExecuteAsync(Cmd("""
            INSERT INTO PublishedGameVersions(GameId,Version,Name,ModeTag,GameRevision,SchemaVersion,SnapshotJson,
                SnapshotSha256,PublishedAtUtc,AssetCount,AssetBytes)
            VALUES(@gameId,@version,@Name,@ModeTag,@GameRevision,1,@json,@sha,@now,@AssetCount,@AssetBytes)
            """,new{gameId,version,report.Name,report.ModeTag,report.GameRevision,json=candidate.Json!,
                sha=report.Fingerprint,now,report.Statistics.AssetCount,report.Statistics.AssetBytes},tx,ct));
        await AuditSqlWriter.WriteAsync(db,tx,actorProvider.GetCurrent(),"Game",gameId,"Update",ct,
            JsonSerializer.Serialize(new{operation="PublishGame",version,gameRevision=report.GameRevision,
                sha256=report.Fingerprint,report.Statistics.AssetCount,report.Statistics.AssetBytes}));
        var info=new PublishedGameInfo(gameId,version,report.Name,report.ModeTag,report.GameRevision,
            report.Fingerprint!,now,report.Statistics.AssetCount,report.Statistics.AssetBytes);
        tx.Commit();return new(true,info);
    }

    public async Task<PublishedGamePage> ListAsync(long? gameId,int page,int pageSize,bool latestOnly,CancellationToken ct)
    {
        if(gameId is <=0||page<1||pageSize is <1 or >100)throw new ApiValidationException("Filtres ou pagination invalides.");
        await using var db=await factory.OpenReadOnlyAsync(ct);using var tx=db.BeginTransaction(deferred:true);
        const string filter="""
            FROM PublishedGameVersions p WHERE (@gameId IS NULL OR p.GameId=@gameId)
            AND (@latestOnly=0 OR (p.Version=(SELECT MAX(x.Version) FROM PublishedGameVersions x WHERE x.GameId=p.GameId)
                AND EXISTS(SELECT 1 FROM Games g WHERE g.Id=p.GameId AND g.IsArchived=0)))
            """;
        var args=new{gameId,pageSize,offset=((long)page-1)*pageSize,latestOnly};
        var total=await db.ExecuteScalarAsync<long>(Cmd("SELECT COUNT(*) "+filter,args,tx,ct));
        var rows=await db.QueryAsync<Row>(Cmd("SELECT "+Columns+" "+filter+" ORDER BY PublishedAtUtc DESC,GameId DESC,Version DESC LIMIT @pageSize OFFSET @offset",args,tx,ct));
        tx.Commit();return new(rows.Select(x=>x.Info()).ToList(),total,page,pageSize);
    }

    public async Task<PublishedSnapshotFile?> SnapshotAsync(long gameId,long version,CancellationToken ct)
    {
        Id(gameId,version);
        await using var db=await factory.OpenReadOnlyAsync(ct);using var tx=db.BeginTransaction(deferred:true);
        var row=await db.QuerySingleOrDefaultAsync<Row>(Cmd("SELECT "+Columns+",SnapshotJson FROM PublishedGameVersions WHERE GameId=@gameId AND Version=@version",
            new{gameId,version},tx,ct));
        if(row is null)return null;
        var bytes=Encoding.UTF8.GetBytes(row.SnapshotJson);
        if(PublicationCandidateBuilder.Hash(bytes)!=row.SnapshotSha256)
            throw new ApiConflictException("L'instantané publié ne correspond plus à son empreinte.");
        tx.Commit();return new(row.Info(),bytes);
    }

    public async Task<PublishedAssetFile?> AssetAsync(long gameId,long version,string key,CancellationToken ct)
    {
        Id(gameId,version);
        if(key is null||key.Length is <1 or >80||!Regex.IsMatch(key,@"\A[a-z0-9-]+\z",RegexOptions.CultureInvariant))
            throw new ApiValidationException("Identifiant de ressource invalide.");
        await using var db=await factory.OpenReadOnlyAsync(ct);using var tx=db.BeginTransaction(deferred:true);
        var row=await db.QuerySingleOrDefaultAsync<BlobRow>(Cmd("""
            SELECT b.Sha256,b.SizeBytes,b.Bytes FROM PublishedGameAssets a JOIN PublishedAssetBlobs b ON b.Sha256=a.Sha256
            JOIN PublishedGameVersions p ON p.GameId=a.GameId AND p.Version=a.Version
            WHERE a.GameId=@gameId AND a.Version=@version AND a.AssetKey=@key
            """,new{gameId,version,key},tx,ct));
        if(row is null)return null;
        if(row.SizeBytes!=row.Bytes.LongLength||PublicationCandidateBuilder.Hash(row.Bytes)!=row.Sha256)
            throw new ApiConflictException("Ressource publiée endommagée.");
        tx.Commit();return new(key,row.Sha256,row.Bytes);
    }
}
