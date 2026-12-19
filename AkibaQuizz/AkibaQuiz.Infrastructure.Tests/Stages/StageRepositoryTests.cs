using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using AkibaQuiz.Application.Auditing;
using AkibaQuiz.Application.Interfaces;
using AkibaQuiz.Application.Services;
using AkibaQuiz.Application.Validation;
using AkibaQuiz.Contracts;
using AkibaQuiz.Contracts.Models.Stages;
using AkibaQuiz.Infrastructure.Database;
using AkibaQuiz.Infrastructure.Repositories;
using Dapper;
using Microsoft.Data.Sqlite;
using Xunit;

namespace AkibaQuiz.Infrastructure.Tests.Stages;

public sealed class StageRepositoryTests
{
    private static readonly CancellationToken Ct=CancellationToken.None;
    private static readonly byte[] Png=Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAYAAABytg0kAAAAFElEQVR4nGPkEpH7z8DAwMDEAAUAEdQBP7OwJB0AAAAASUVORK5CYII=");
    private static string Sha(byte[] bytes)=>Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    private sealed class Actor(string name="mvp-f1") : IAuditActorProvider
    {
        public AuditActor GetCurrent()=>new("System",name,null);
    }
    private static string ReadRepoFile(string relative)
    {
        for(var dir=new DirectoryInfo(AppContext.BaseDirectory);dir is not null;dir=dir.Parent)
        {
            var path=Path.Combine(dir.FullName,relative);
            if(File.Exists(path))return File.ReadAllText(path);
        }
        throw new FileNotFoundException(relative);
    }
    private static StageManifest Manifest()=>new()
    {
        SchemaVersion=1,StageId="uid://test123",Name="Décor Test",ScenePath="res://Scenes/Test.tscn",
        CaptureRevision=new string('a',64),ExportedAtUtc=DateTimeOffset.Parse("2026-12-19T04:35:11Z"),
        Map=new StageMap
        {
            ImageFile="stage.png",WidthPx=2,HeightPx=2,ImageSha256=Sha(Png),
            Bounds=new StageBounds {MinX=-1,MaxX=1,MinZ=2,MaxZ=4},
            GeometryHeightRange=new StageHeightRange {MinY=0,MaxY=3},
            Projection="orthographic",ImageXAxis="+X",ImageYAxis="+Z"
        }
    };
    private static MemoryStream Archive(string json,byte[]? png=null,string folder="",string jsonName="stage.json",bool duplicate=false)
    {
        var mem=new MemoryStream();
        using(var z=new ZipArchive(mem,ZipArchiveMode.Create,true))
        {
            if(folder.Length>0)z.CreateEntry(folder);
            using(var f=z.CreateEntry(folder+jsonName).Open())f.Write(Encoding.UTF8.GetBytes(json));
            using(var f=z.CreateEntry(folder+"stage.png").Open())f.Write(png??Png);
            if(duplicate)using(var f=z.CreateEntry(folder+"stage.png").Open())f.Write(png??Png);
        }
        mem.Position=0;return mem;
    }
    private static MemoryStream Archive(StageManifest m,byte[]? png=null,string folder="")
        =>Archive(StagePackageReader.Serialize(m),png,folder);

    private sealed class Fixture : IAsyncDisposable
    {
        public string Pathname {get;}=Path.Combine(Path.GetTempPath(),$"akiba-mvp-f1-{Guid.NewGuid():N}.db");
        public IStageService Service {get;private set;}=null!;
        public SqliteConnection Open()=>new(new SqliteConnectionStringBuilder
        {DataSource=Pathname,ForeignKeys=true,Pooling=false}.ToString());
        public async Task InitializeAsync(string actor="mvp-f1")
        {
            await using var db=Open();await db.OpenAsync();
            await db.ExecuteAsync(ReadRepoFile("database/tests/fixtures/MvpF1_PreSchema.sql"));
            await db.ExecuteAsync("""
                INSERT INTO SchemaMigrations VALUES('MVP-A-001','x'),('MVP-B-001','x'),('MVP-E-001','x');
                INSERT INTO GameModes(Id,Name,Tag,DateCreation,DateUpdated,Author) VALUES
                    (1,'Arcade','ARCADE','x','x','test'),(2,'Rush','AKIBA_RUSH','x','x','test'),(3,'Quest','AKIBA_QUEST','x','x','test');
                INSERT INTO ChallengeTypes(Code,Name,Family) VALUES
                    ('QUESTION_ANSWER','QA','Response'),('QCM_SINGLE','QCM','Response'),('TRUE_FALSE','VF','Response'),
                    ('QCM_MULTIPLE','MULTI','Response'),('ESTIMATION','EST','Response'),('VIDEO_EXTRACT','VIDEO','Media'),
                    ('RISK','RISK','Mechanic'),('ALL_OR_NOTHING','ALL','Mechanic');
                INSERT INTO ChallengeTypeModes SELECT t.Code,m.Id FROM ChallengeTypes t CROSS JOIN GameModes m;
                INSERT INTO Games(Id,Name,Author,IdGameMode) VALUES(10,'Legacy','test',1);
                INSERT INTO Challenges(Id,TypeCode,Name,ConfigurationJson,Author,CreatedAtUtc,UpdatedAtUtc)
                   VALUES(1,'ESTIMATION','Test estimation','{}','test','x','x');
                INSERT INTO ChallengeModes VALUES(1,'ESTIMATION',1);
                INSERT INTO AuditEvents(Id,OccurredAtUtc,EntityType,EntityId,Action,ActorType,ActorId,DetailsJson)
                   VALUES(5,'2026-01-01','Challenge',1,'Create','System','test','{}'),
                         (50,'2026-01-01','Game',10,'Create','System','test','{}');
                DELETE FROM AuditEvents WHERE Id=50;
                """);
            await db.ExecuteAsync(ReadRepoFile("database/migrations/004_MvpF1_Stages.sql"));
            Service=new StageService(new StageRepository(new SqliteConnectionFactory(Pathname),new Actor(actor)));
        }
        public ValueTask DisposeAsync()
        {
            SqliteConnection.ClearAllPools();
            if(File.Exists(Pathname))File.Delete(Pathname);
            return ValueTask.CompletedTask;
        }
    }

    [Fact]
    public async Task MigrationPreservesChallengeGameAndAuditHighWaterAndRejectsReplay()
    {
        await using var fx=new Fixture();await fx.InitializeAsync();
        await using var db=fx.Open();await db.OpenAsync();
        Assert.Equal(1L,await db.ExecuteScalarAsync<long>("SELECT count(*) FROM Challenges WHERE Id=1"));
        Assert.Equal(1L,await db.ExecuteScalarAsync<long>("SELECT count(*) FROM GameDraftConfigurations WHERE IdGame=10"));
        Assert.Equal(1L,await db.ExecuteScalarAsync<long>("SELECT count(*) FROM AuditEvents WHERE Id=5"));
        Assert.Equal(50L,await db.ExecuteScalarAsync<long>("SELECT seq FROM sqlite_sequence WHERE name='AuditEvents'"));
        Assert.Equal("ok",await db.ExecuteScalarAsync<string>("PRAGMA integrity_check"));
        Assert.Empty(await db.QueryAsync("PRAGMA foreign_key_check"));
        await Assert.ThrowsAsync<SqliteException>(()=>db.ExecuteAsync(ReadRepoFile("database/migrations/004_MvpF1_Stages.sql")));
        await db.ExecuteAsync("ROLLBACK;");
    }

    [Fact]
    public async Task CreatesImmutableCaptureAndReimportIsIdempotentEvenWithNewExportTime()
    {
        await using var fx=new Fixture();await fx.InitializeAsync();
        var m=Manifest();
        using var a=Archive(m,folder:"TestExport/");
        var created=await fx.Service.ImportAsync(a,Ct);
        Assert.True(created.Created);
        Assert.Equal(1L,created.Detail.Capture.VersionNumber);
        using var b=Archive(m with {ExportedAtUtc=m.ExportedAtUtc.AddMinutes(4)});
        var retry=await fx.Service.ImportAsync(b,Ct);
        Assert.False(retry.Created);
        Assert.Equal(created.Detail,retry.Detail);
        var page=await fx.Service.SearchAsync(new StageSearchQuery {Text="test"},Ct);
        Assert.Single(page.Items);
        Assert.Equal(1L,page.Items[0].CaptureCount);
        var history=await fx.Service.HistoryAsync(created.Detail.Capture.IdStage,1,25,Ct);
        Assert.Single(history!.Items);
        var file=await fx.Service.GetFileAsync(created.Detail.Capture.Id,Ct);
        Assert.Equal(Png,file!.Png);
        var export=await fx.Service.ExportAsync(created.Detail.Capture.Id,Ct);
        using var stream=new MemoryStream(export!);
        var roundTrip=await StagePackageReader.ReadAsync(stream,Ct);
        Assert.Equal(m,roundTrip.Manifest);
        Assert.Equal(Png,roundTrip.Png);
        await using var db=fx.Open();await db.OpenAsync();
        Assert.Equal(1L,await db.ExecuteScalarAsync<long>("SELECT count(*) FROM AuditEvents WHERE EntityType='StageCapture' AND Id>50"));
        await Assert.ThrowsAsync<SqliteException>(()=>db.ExecuteAsync("UPDATE StageCaptures SET Name='Changed'"));
        await Assert.ThrowsAsync<SqliteException>(()=>db.ExecuteAsync("DELETE FROM StageMapImages"));
        await Assert.ThrowsAsync<SqliteException>(()=>db.ExecuteAsync("DELETE FROM StageCaptures"));
    }

    [Fact]
    public async Task NewRevisionDeduplicatesImageKeepsHistoryAndCollisionDoesNotOverwrite()
    {
        await using var fx=new Fixture();await fx.InitializeAsync();
        var m=Manifest();
        using var a=Archive(m);
        var first=await fx.Service.ImportAsync(a,Ct);
        using var b=Archive(m with {CaptureRevision=new string('b',64),Name="Décor renommé"});
        var second=await fx.Service.ImportAsync(b,Ct);
        Assert.Equal(first.Detail.Capture.IdStage,second.Detail.Capture.IdStage);
        Assert.Equal(2L,second.Detail.Capture.VersionNumber);
        using var collision=Archive(m with {Name="Autre contenu"});
        await Assert.ThrowsAsync<ApiConflictException>(()=>fx.Service.ImportAsync(collision,Ct));
        var page=await fx.Service.SearchAsync(new StageSearchQuery(),Ct);
        Assert.Equal(2L,page.Items[0].CaptureCount);
        Assert.Equal("Décor renommé",page.Items[0].LastImported.Name);
        var history=await fx.Service.HistoryAsync(first.Detail.Capture.IdStage,1,1,Ct);
        Assert.Equal(second.Detail.Capture.Id,Assert.Single(history!.Items).Id);
        Assert.Equal("Décor Test",(await fx.Service.GetCaptureAsync(first.Detail.Capture.Id,Ct))!.Capture.Name);
        await using var db=fx.Open();await db.OpenAsync();
        Assert.Equal(1L,await db.ExecuteScalarAsync<long>("SELECT count(*) FROM StageMapImages"));
        Assert.Equal(2L,await db.ExecuteScalarAsync<long>("SELECT count(*) FROM AuditEvents WHERE EntityType='StageCapture'"));
    }

    [Theory]
    [InlineData("uid")]
    [InlineData("bounds")]
    [InlineData("axis")]
    [InlineData("sha")]
    [InlineData("dimensions")]
    [InlineData("schema")]
    [InlineData("scene")]
    [InlineData("crc")]
    [InlineData("unknown")]
    [InlineData("duplicate-property")]
    [InlineData("missing")]
    [InlineData("traversal")]
    [InlineData("duplicate-file")]
    public async Task InvalidPackagesRejectedWithoutWrites(string invalid)
    {
        await using var fx=new Fixture();await fx.InitializeAsync();
        var m=Manifest();var img=Png.ToArray();
        m=invalid switch
        {
            "uid"=>m with {StageId="test"},
            "bounds"=>m with {Map=m.Map with {Bounds=m.Map.Bounds with {MaxX=-2}}},
            "axis"=>m with {Map=m.Map with {ImageYAxis="-Z"}},
            "sha"=>m with {Map=m.Map with {ImageSha256=new string('0',64)}},
            "dimensions"=>m with {Map=m.Map with {WidthPx=3,HeightPx=3}},
            "schema"=>m with {SchemaVersion=2},
            "scene"=>m with {ScenePath="res://../Test.tscn"},
            _=>m
        };
        if(invalid=="crc")
        {
            img[^1]^=1;
            m=m with {Map=m.Map with {ImageSha256=Sha(img)}};
        }
        var json=StagePackageReader.Serialize(m);
        if(invalid=="unknown")json=json.Insert(1,"\"futureField\":true,");
        if(invalid=="duplicate-property")json=json.Insert(1,"\"schemaVersion\":1,");
        if(invalid=="missing")json=json.Replace("\"schemaVersion\":1,","");
        using var zip=Archive(json,img,jsonName:invalid=="traversal"?"../stage.json":"stage.json",
            duplicate:invalid=="duplicate-file");
        await Assert.ThrowsAsync<ApiValidationException>(()=>fx.Service.ImportAsync(zip,Ct));
        await using var db=fx.Open();await db.OpenAsync();
        Assert.Equal(0L,await db.ExecuteScalarAsync<long>("SELECT count(*) FROM StageDecorations"));
        Assert.Equal(0L,await db.ExecuteScalarAsync<long>("SELECT count(*) FROM StageMapImages"));
        Assert.Equal(0L,await db.ExecuteScalarAsync<long>("SELECT count(*) FROM StageCaptures"));
        Assert.Equal(1L,await db.ExecuteScalarAsync<long>("SELECT count(*) FROM AuditEvents"));
    }

    [Fact]
    public async Task AuditFailureRollsBackEvenTheImageAndDecor()
    {
        await using var fx=new Fixture();await fx.InitializeAsync("");
        using var zip=Archive(Manifest());
        await Assert.ThrowsAsync<InvalidOperationException>(()=>fx.Service.ImportAsync(zip,Ct));
        await using var db=fx.Open();await db.OpenAsync();
        foreach(var table in new[]{"StageDecorations","StageMapImages","StageCaptures"})
            Assert.Equal(0L,await db.ExecuteScalarAsync<long>($"SELECT count(*) FROM {table}"));
    }

    [Fact]
    public async Task ActualSssReferenceIfSuppliedRoundTripsWithoutChangingPng()
    {
        // Test-MvpF1.ps1 always sets this to the bundled original export.
        var path=Environment.GetEnvironmentVariable("AKIBA_MVP_F1_STAGE_ZIP");
        if(string.IsNullOrEmpty(path))return;
        await using var fx=new Fixture();await fx.InitializeAsync();
        await using var stream=File.OpenRead(path);
        var created=await fx.Service.ImportAsync(stream,Ct);
        Assert.Equal("uid://b4r30oe4jailx",created.Detail.Manifest.StageId);
        Assert.Equal(1360,created.Detail.Manifest.Map.WidthPx);
        Assert.Equal(2048,created.Detail.Manifest.Map.HeightPx);
        Assert.Equal("62a6246b71f4093c3509df44f6b4204b50751d733728633338b91ccb85996126",created.Detail.Manifest.Map.ImageSha256);
        using var export=new MemoryStream((await fx.Service.ExportAsync(created.Detail.Capture.Id,Ct))!);
        var read=await StagePackageReader.ReadAsync(export,Ct);
        Assert.Equal(created.Detail.Manifest,read.Manifest);
        Assert.Equal(created.Detail.Manifest.Map.ImageSha256,Sha(read.Png));
    }
}
