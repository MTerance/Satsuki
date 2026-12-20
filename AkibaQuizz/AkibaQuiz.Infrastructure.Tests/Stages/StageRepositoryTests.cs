using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.Json;
using AkibaQuiz.Application.Auditing;
using AkibaQuiz.Application.Interfaces;
using AkibaQuiz.Application.Services;
using AkibaQuiz.Application.Validation;
using AkibaQuiz.Contracts;
using AkibaQuiz.Contracts.Models.Stages;
using AkibaQuiz.Contracts.Models.Boards;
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
        public IStageGeometryService Geometry {get;private set;}=null!;
        public SqliteConnection Open()=>new(new SqliteConnectionStringBuilder
        {DataSource=Pathname,ForeignKeys=true,Pooling=false}.ToString());
        public async Task InitializeAsync(string actor="mvp-f1",bool geometry=false)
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
            if(geometry)await db.ExecuteAsync(ReadRepoFile("database/migrations/005_MvpF3_StageGeometry.sql"));
            var factory=new SqliteConnectionFactory(Pathname);
            Service=new StageService(new StageRepository(factory,new Actor(actor)));
            Geometry=new StageGeometryService(new StageGeometryRepository(factory),Service);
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

    private static string Rehash(JsonObject geometry)
    {
        var raw=geometry.ToJsonString();
        geometry["surfaceRevision"]=Sha(Encoding.UTF8.GetBytes(StageGeometryReader.RevisionPayload(raw)));
        return geometry.ToJsonString();
    }

    private static JsonObject GeometryJson(StageManifest m,string? profile=null)
    {
        var a="00000000-0000-0000-0000-000000000001";
        var b="00000000-0000-0000-0000-000000000002";
        JsonObject Vector(double x,double y,double z)=>new(){["x"]=x,["y"]=y,["z"]=z};
        JsonObject Surface(string id,string name,double x,bool placement)=>new()
        {
            ["id"]=id,["name"]=name,["level"]="RDC",["center"]=Vector(x,0,3),
            ["rotationDegrees"]=Vector(0,0,0),["width"]=1,["depth"]=1,
            ["placementAllowed"]=placement,["traversalAllowed"]=true,
            ["axisU"]=Vector(1,0,0),["axisV"]=Vector(0,0,1),["normal"]=Vector(0,1,0),
            ["vertices"]=new JsonArray(Vector(x-.5,0,2.5),Vector(x-.5,0,3.5),Vector(x+.5,0,3.5),Vector(x+.5,0,2.5)),
            ["triangleIndices"]=new JsonArray(0,1,2,0,2,3)
        };
        return new JsonObject
        {
            ["schemaVersion"]=2,["stageId"]=m.StageId,["captureRevision"]=m.CaptureRevision,["imageSha256"]=m.Map.ImageSha256,
            ["profileId"]=profile??"00000000-0000-0000-0000-000000000010",
            ["coordinateSystem"]=new JsonObject{["handedness"]="right",["up"]="+Y",["forward"]="-Z",["right"]="+X",["units"]="godotWorldUnit",["eulerOrder"]="YXZ"},
            ["spatialValidation"]="authorDefinedPlanesAndLinks",
            ["surfaces"]=new JsonArray(Surface(a,"Jeu",-0.5,true),Surface(b,"Transit",0.5,false)),
            ["connections"]=new JsonArray(new JsonObject
            {
                ["id"]="00000000-0000-0000-0000-000000000003",["name"]="Passage",["kind"]="Walk",["bidirectional"]=true,
                ["from"]=new JsonObject{["surfaceId"]=a,["u"]=1,["v"]=0.5,["position"]=Vector(0,0,3)},
                ["to"]=new JsonObject{["surfaceId"]=b,["u"]=0,["v"]=0.5,["position"]=Vector(0,0,3)}
            }),
            ["surfaceRevision"]=new string('a',64),["exportedAtUtc"]="2026-12-20T17:57:20Z"
        };
    }

    private static MemoryStream GeometryArchive(StageManifest m,string geometry,string prefix="")
    {
        var mem=new MemoryStream();
        using(var z=new ZipArchive(mem,ZipArchiveMode.Create,true))
        {
            if(prefix.Length>0)z.CreateEntry(prefix);
            foreach(var pair in new[]{("stage.json",Encoding.UTF8.GetBytes(StagePackageReader.Serialize(m))),
                ("stage.png",Png),("stage-surfaces.json",Encoding.UTF8.GetBytes(geometry))})
                using(var f=z.CreateEntry(prefix+pair.Item1).Open())f.Write(pair.Item2);
        }
        mem.Position=0;return mem;
    }

    [Fact]
    public async Task F3_MigrationPreservesExistingF1CaptureImageAndAudit()
    {
        await using var fx=new Fixture();await fx.InitializeAsync();
        var m=Manifest();using var zip=Archive(m);
        var capture=await fx.Service.ImportAsync(zip,Ct);
        await using(var db=fx.Open())
        {
            await db.OpenAsync();
            var oldAudit=await db.ExecuteScalarAsync<long>("SELECT seq FROM sqlite_sequence WHERE name='AuditEvents'");
            await db.ExecuteAsync(ReadRepoFile("database/migrations/005_MvpF3_StageGeometry.sql"));
            Assert.Equal(oldAudit,await db.ExecuteScalarAsync<long>("SELECT seq FROM sqlite_sequence WHERE name='AuditEvents'"));
            Assert.Equal(1L,await db.ExecuteScalarAsync<long>("SELECT count(*) FROM StageCaptures"));
            Assert.Equal(1L,await db.ExecuteScalarAsync<long>("SELECT count(*) FROM StageMapImages"));
            Assert.Equal(0L,await db.ExecuteScalarAsync<long>("SELECT count(*) FROM StageGeometryRevisions"));
            Assert.Empty(await db.QueryAsync("PRAGMA foreign_key_check"));
            Assert.Equal("ok",await db.ExecuteScalarAsync<string>("PRAGMA integrity_check"));
        }
        Assert.Equal(Png,(await fx.Service.GetFileAsync(capture.Detail.Capture.Id,Ct))!.Png);
        Assert.Equal(capture.Detail,await fx.Service.GetCaptureAsync(capture.Detail.Capture.Id,Ct));
    }

    [Fact]
    public async Task F3_ExistingCaptureGetsVersionedGeometryWithoutDuplicatePng()
    {
        await using var fx=new Fixture();await fx.InitializeAsync(geometry:true);
        var m=Manifest();
        using var captureZip=Archive(m);
        var capture=await fx.Service.ImportAsync(captureZip,Ct);
        var json=GeometryJson(m);
        var raw=Rehash(json);
        using var zip=GeometryArchive(m,raw,"Export/");
        var first=await fx.Service.ImportAsync(zip,Ct);
        Assert.True(first.Created);
        Assert.True(first.Geometry!.Created);
        Assert.Equal(capture.Detail.Capture.Id,first.Geometry.Geometry.IdCapture);
        Assert.Equal(1L,first.Geometry.Geometry.VersionNumber);
        json["exportedAtUtc"]="2026-12-21T17:57:20Z";
        using var zip2=GeometryArchive(m,json.ToJsonString());
        var retry=await fx.Service.ImportAsync(zip2,Ct);
        Assert.False(retry.Created);Assert.False(retry.Geometry!.Created);
        Assert.Equal(first.Geometry.Geometry,retry.Geometry.Geometry);
        json["surfaces"]![0]!["name"]="Jeu modifié";
        using var changed=GeometryArchive(m,Rehash(json));
        var second=await fx.Service.ImportAsync(changed,Ct);
        Assert.Equal(2L,second.Geometry!.Geometry.VersionNumber);
        var history=await fx.Geometry.HistoryAsync(capture.Detail.Capture.Id,1,1,Ct);
        Assert.Equal(2L,history!.TotalCount);
        Assert.Equal(second.Geometry.Geometry.Id,Assert.Single(history.Items).Id);
        Assert.Equal("Jeu",(await fx.Geometry.GetAsync(first.Geometry.Geometry.Id,Ct))!.Manifest.Surfaces[0].Name);
        // Same profile, another immutable capture: AQW version sequence continues.
        var next=m with{CaptureRevision=new string('b',64)};
        using var nextZip=GeometryArchive(next,Rehash(GeometryJson(next)));
        var third=await fx.Service.ImportAsync(nextZip,Ct);
        Assert.Equal(3L,third.Geometry!.Geometry.VersionNumber);
        Assert.NotEqual(first.Geometry.Geometry.IdCapture,third.Geometry.Geometry.IdCapture);
        using var exported=new MemoryStream((await fx.Geometry.ExportAsync(first.Geometry.Geometry.Id,Ct))!);
        var reread=await StagePackageReader.ReadAsync(exported,Ct);
        Assert.Equal(raw,reread.Geometry!.ManifestJson);
        Assert.Equal(Png,reread.Png);
        await using var db=fx.Open();await db.OpenAsync();
        Assert.Equal(1L,await db.ExecuteScalarAsync<long>("SELECT count(*) FROM StageMapImages"));
        Assert.Equal(2L,await db.ExecuteScalarAsync<long>("SELECT count(*) FROM StageCaptures"));
        Assert.Equal(3L,await db.ExecuteScalarAsync<long>("SELECT count(*) FROM StageGeometryRevisions"));
        Assert.Equal(6L,await db.ExecuteScalarAsync<long>("SELECT count(*) FROM StageGeometrySurfaces"));
        Assert.Equal(3L,await db.ExecuteScalarAsync<long>("SELECT count(*) FROM StageGeometryConnections"));
        Assert.Equal(3L,await db.ExecuteScalarAsync<long>("SELECT count(*) FROM AuditEvents WHERE EntityType='StageGeometryRevision'"));
        Assert.Empty(await db.QueryAsync("PRAGMA foreign_key_check"));
        await Assert.ThrowsAsync<SqliteException>(()=>db.ExecuteAsync("UPDATE StageGeometrySurfaces SET Name='bad'"));
        await Assert.ThrowsAsync<SqliteException>(()=>db.ExecuteAsync("DELETE FROM StageGeometryRevisions"));
    }

    [Theory]
    [InlineData("digest")]
    [InlineData("capture")]
    [InlineData("rotation")]
    [InlineData("vertex")]
    [InlineData("anchor")]
    [InlineData("orphan")]
    [InlineData("nontraversable")]
    [InlineData("duplicate")]
    [InlineData("kind")]
    [InlineData("unknown")]
    public async Task F3_InvalidGeometryMakesNoWrites(string reason)
    {
        await using var fx=new Fixture();await fx.InitializeAsync(geometry:true);
        var m=Manifest();var g=GeometryJson(m);
        var surfaces=g["surfaces"]!.AsArray();var links=g["connections"]!.AsArray();
        switch(reason)
        {
            case "capture":g["captureRevision"]=new string('f',64);break;
            case "rotation":surfaces[0]!["rotationDegrees"]!["y"]=90;break;
            case "vertex":surfaces[0]!["vertices"]![0]!["y"]=3;break;
            case "anchor":links[0]!["from"]!["position"]!["y"]=1;break;
            case "orphan":links[0]!["from"]!["surfaceId"]=Guid.NewGuid().ToString("D");break;
            case "nontraversable":surfaces[1]!["traversalAllowed"]=false;break;
            case "duplicate":
                var duplicate=links[0]!.DeepClone();duplicate["id"]=Guid.NewGuid().ToString("D");links.Add(duplicate);break;
            case "kind":links[0]!["kind"]="Escalator";break;
        }
        var raw=reason=="digest"?g.ToJsonString():Rehash(g);
        if(reason=="unknown")raw=raw.Insert(1,"\"unexpected\":true,");
        using var zip=GeometryArchive(m,raw);
        await Assert.ThrowsAsync<ApiValidationException>(()=>fx.Service.ImportAsync(zip,Ct));
        await using var db=fx.Open();await db.OpenAsync();
        foreach(var table in new[]{"StageDecorations","StageMapImages","StageCaptures","StageGeometryRevisions","StageGeometrySurfaces","StageGeometryConnections"})
            Assert.Equal(0L,await db.ExecuteScalarAsync<long>($"SELECT count(*) FROM {table}"));
    }

    [Fact]
    public async Task F3_AtomicRollbackWhenGeometryAuditFails()
    {
        await using var fx=new Fixture();await fx.InitializeAsync(geometry:true);
        await using(var db=fx.Open())
        {
            await db.OpenAsync();
            await db.ExecuteAsync("""
                CREATE TRIGGER TestFailGeometryAudit BEFORE INSERT ON AuditEvents
                WHEN NEW.EntityType='StageGeometryRevision'
                BEGIN SELECT RAISE(ABORT,'test audit failure'); END;
                """);
        }
        var m=Manifest();using var zip=GeometryArchive(m,Rehash(GeometryJson(m)));
        await Assert.ThrowsAsync<SqliteException>(()=>fx.Service.ImportAsync(zip,Ct));
        await using var check=fx.Open();await check.OpenAsync();
        foreach(var table in new[]{"StageDecorations","StageMapImages","StageCaptures","StageGeometryRevisions","StageGeometrySurfaces","StageGeometryConnections"})
            Assert.Equal(0L,await check.ExecuteScalarAsync<long>($"SELECT count(*) FROM {table}"));
        Assert.Equal(1L,await check.ExecuteScalarAsync<long>("SELECT count(*) FROM AuditEvents"));
    }

    [Fact]
    public async Task F3_ActualSssReferenceIfSuppliedRoundTrips()
    {
        var path=Environment.GetEnvironmentVariable("AKIBA_MVP_F3_STAGE_ZIP");
        if(string.IsNullOrEmpty(path))return;
        await using var fx=new Fixture();await fx.InitializeAsync(geometry:true);
        await using var stream=File.OpenRead(path);
        var imported=await fx.Service.ImportAsync(stream,Ct);
        var g=imported.Geometry!.Geometry;
        Assert.Equal(33,g.SurfaceCount);Assert.Equal(45,g.ConnectionCount);
        var detail=await fx.Geometry.GetAsync(g.Id,Ct);
        Assert.Equal(16,detail!.Manifest.Surfaces.Count(s=>!s.PlacementAllowed&&s.TraversalAllowed));
        Assert.Equal("0ebdc103ec2916b31115d358f84edcce4a8b109a42f5bb92cec08973c518937b",g.SurfaceRevision);
        using var zip=new MemoryStream((await fx.Geometry.ExportAsync(g.Id,Ct))!);
        var restored=await StagePackageReader.ReadAsync(zip,Ct);
        Assert.Equal(g.SurfaceRevision,restored.Geometry!.Manifest.SurfaceRevision);
        await using var db=fx.Open();await db.OpenAsync();
        Assert.Equal(33L,await db.ExecuteScalarAsync<long>("SELECT count(*) FROM StageGeometrySurfaces"));
        Assert.Equal(45L,await db.ExecuteScalarAsync<long>("SELECT count(*) FROM StageGeometryConnections"));
    }

    [Fact]
    public async Task F4_DraftCrudRequiresPlacementAndRevisionAndRollsBackAuditFailure()
    {
        await using var fx=new Fixture();await fx.InitializeAsync(geometry:true);
        var m=Manifest();using var zip=GeometryArchive(m,Rehash(GeometryJson(m)));
        var imported=await fx.Service.ImportAsync(zip,Ct);
        var g=imported.Geometry!.Geometry;
        await using(var db=fx.Open())
        {
            await db.OpenAsync();
            var oldAudit=await db.ExecuteScalarAsync<long>("SELECT seq FROM sqlite_sequence WHERE name='AuditEvents'");
            await db.ExecuteAsync(ReadRepoFile("database/migrations/006_MvpF4_BoardDesigner.sql"));
            Assert.Equal(oldAudit,await db.ExecuteScalarAsync<long>("SELECT seq FROM sqlite_sequence WHERE name='AuditEvents'"));
            Assert.Equal(2L,await db.ExecuteScalarAsync<long>("SELECT count(*) FROM StageGeometrySurfaces"));
            Assert.Equal(1L,await db.ExecuteScalarAsync<long>("SELECT count(*) FROM StageMapImages"));
            Assert.Empty(await db.QueryAsync("PRAGMA foreign_key_check"));
        }
        var repo=new BoardLayoutRepository(new SqliteConnectionFactory(fx.Pathname));
        var service=new BoardLayoutService(repo,fx.Geometry,fx.Service,new Actor("mvp-f4"));
        var result=await service.CreateAsync(new(){IdGeometry=g.Id,Name="Plateau test"},Ct);
        var id=result.Draft.Board.Id;
        Assert.Equal(1L,result.Draft.Board.Revision);Assert.Empty(result.Draft.Cells);
        var surface=result.Geometry.Manifest.Surfaces[0];var transit=result.Geometry.Manifest.Surfaces[1];
        var c=new BoardCellInput{CellId=Guid.NewGuid().ToString("D"),SurfaceId=surface.Id,U=.75,V=.25,RotationDegrees=90,Label="A"};
        var req=new SaveBoardLayoutRequest{ExpectedRevision=1,Name="Modifié",Cells=[c],
            Grids=[new(){SurfaceId=surface.Id,Snap=true,Step=.25}]};
        await Assert.ThrowsAsync<ApiValidationException>(()=>service.SaveAsync(id,req with{Cells=[c with{SurfaceId=transit.Id}]},Ct));
        await Assert.ThrowsAsync<ApiValidationException>(()=>service.SaveAsync(id,req with{Cells=[c with{U=1.1}]},Ct));
        await Assert.ThrowsAsync<ApiValidationException>(()=>service.SaveAsync(id,req with{Cells=[c,c]},Ct));
        await Assert.ThrowsAsync<ApiValidationException>(()=>service.SaveAsync(id,req with{Grids=[new(){SurfaceId=transit.Id,Snap=true,Step=1}]},Ct));
        var saved=await service.SaveAsync(id,req,Ct);
        Assert.Equal(2L,saved.Draft.Board.Revision);
        var cell=Assert.Single(saved.Draft.Cells);
        Assert.Equal(c.CellId,cell.Placement.CellId);
        Assert.Equal(-.25,cell.Position.X,8);Assert.Equal(0,cell.Position.Y,8);Assert.Equal(2.75,cell.Position.Z,8);
        Assert.Equal(.25,Assert.Single(saved.Draft.Grids).Step);
        Assert.Equal(1L,(await service.SearchAsync(1,25,Ct)).TotalCount);
        await Assert.ThrowsAsync<ApiConflictException>(()=>service.SaveAsync(id,req,Ct));
        var current=await service.GetAsync(id,Ct);
        Assert.Equal(c.CellId,Assert.Single(current!.Draft.Cells).Placement.CellId);
        await using(var db=fx.Open())
        {
            await db.OpenAsync();
            await Assert.ThrowsAsync<SqliteException>(()=>db.ExecuteAsync(
                "UPDATE BoardLayoutCells SET SurfaceId=@sid WHERE IdBoard=@id",new{sid=transit.Id,id}));
            await db.ExecuteAsync("""
                CREATE TRIGGER TestFailBoardAudit BEFORE INSERT ON AuditEvents
                WHEN NEW.EntityType='BoardLayout' AND NEW.Action='Update'
                BEGIN SELECT RAISE(ABORT,'test audit failure'); END;
                """);
        }
        var next=req with{ExpectedRevision=2,Cells=[],Grids=[]};
        await Assert.ThrowsAsync<SqliteException>(()=>service.SaveAsync(id,next,Ct));
        current=await service.GetAsync(id,Ct);
        Assert.Equal(2L,current!.Draft.Board.Revision);Assert.Single(current.Draft.Cells);Assert.Single(current.Draft.Grids);
        await using(var db=fx.Open())
        {
            await db.OpenAsync();await db.ExecuteAsync("DROP TRIGGER TestFailBoardAudit");
        }
        var removed=await service.SaveAsync(id,next,Ct);
        Assert.Equal(3L,removed.Draft.Board.Revision);Assert.Empty(removed.Draft.Cells);
        await using var verify=fx.Open();await verify.OpenAsync();
        Assert.Equal(3L,await verify.ExecuteScalarAsync<long>("SELECT count(*) FROM AuditEvents WHERE EntityType='BoardLayout'"));
        Assert.Empty(await verify.QueryAsync("PRAGMA foreign_key_check"));
    }

    [Fact]
    public void F4_ComputesHeightOnRotatedAndInclinedSurface()
    {
        // A 30-degree incline in the local V direction; local U is horizontal.
        var s=new StageSurface
        {
            Id=Guid.NewGuid().ToString("D"),Name="Pente",Level="1",
            Center=new(){X=10,Y=20,Z=30},RotationDegrees=new(){X=-30,Y=0,Z=0},
            Width=8,Depth=12,PlacementAllowed=true,TraversalAllowed=true,
            AxisU=new(){X=1,Y=0,Z=0},AxisV=new(){X=0,Y=.5,Z=Math.Sqrt(3)/2},
            Normal=new(){X=0,Y=Math.Sqrt(3)/2,Z=-.5},Vertices=[],TriangleIndices=[]
        };
        var p=BoardPlacement.Position(s,.75,1);
        Assert.Equal(12,p.X,8);Assert.Equal(23,p.Y,8);Assert.Equal(30+3*Math.Sqrt(3),p.Z,8);
    }

    [Fact]
    public async Task F4_RealReferenceDraftUsesGeometryAndKeepsCapture()
    {
        var path=Environment.GetEnvironmentVariable("AKIBA_MVP_F3_STAGE_ZIP");
        if(string.IsNullOrEmpty(path))return;
        await using var fx=new Fixture();await fx.InitializeAsync(geometry:true);
        await using var stream=File.OpenRead(path);
        var imported=await fx.Service.ImportAsync(stream,Ct);
        await using(var db=fx.Open())
        {
            await db.OpenAsync();await db.ExecuteAsync(ReadRepoFile("database/migrations/006_MvpF4_BoardDesigner.sql"));
        }
        var service=new BoardLayoutService(new BoardLayoutRepository(new SqliteConnectionFactory(fx.Pathname)),fx.Geometry,fx.Service,new Actor("mvp-f4"));
        var editor=await service.CreateAsync(new(){IdGeometry=imported.Geometry!.Geometry.Id,Name="Test réel"},Ct);
        var cells=editor.Geometry.Manifest.Surfaces.Where(s=>s.PlacementAllowed).Select(s=>new BoardCellInput
            {CellId=Guid.NewGuid().ToString("D"),SurfaceId=s.Id,U=.5,V=.5,RotationDegrees=0,Label=s.Name}).ToList();
        var saved=await service.SaveAsync(editor.Draft.Board.Id,new(){ExpectedRevision=1,Name="Test réel",Cells=cells,Grids=[]},Ct);
        Assert.Equal(17,saved.Draft.Cells.Count);
        foreach(var c in saved.Draft.Cells)
            Assert.Equal(saved.Geometry.Manifest.Surfaces.Single(s=>s.Id.Equals(c.Placement.SurfaceId,StringComparison.OrdinalIgnoreCase)).Center,c.Position);
        Assert.Equal(33,saved.Geometry.Manifest.Surfaces.Count);
        Assert.Equal(45,saved.Geometry.Manifest.Connections.Count);
        Assert.Equal(imported.Detail.Manifest.Map.ImageSha256,saved.Capture.Manifest.Map.ImageSha256);
    }
}
