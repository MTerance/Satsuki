using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AkibaQuiz.Application.Auditing;
using AkibaQuiz.Application.Interfaces;
using AkibaQuiz.Application.Interfaces.Media;
using AkibaQuiz.Application.Services;
using AkibaQuiz.Contracts.Models.Boards;
using AkibaQuiz.Contracts;
using AkibaQuiz.Contracts.Models.Media;
using AkibaQuiz.Contracts.Models.Publications;
using AkibaQuiz.Infrastructure.Database;
using AkibaQuiz.Infrastructure.Repositories;
using Dapper;
using Microsoft.Data.Sqlite;
using Xunit;

namespace AkibaQuiz.Infrastructure.Tests.Publications;

public sealed class GamePublicationTests
{
    private static readonly CancellationToken Ct=CancellationToken.None;
    private static string ReadRepositoryFile(string relative)
    {
        for(var dir=new DirectoryInfo(AppContext.BaseDirectory);dir is not null;dir=dir.Parent)
        {
            var file=Path.Combine(dir.FullName,relative);
            if(File.Exists(file))return File.ReadAllText(file);
        }
        throw new FileNotFoundException(relative);
    }
    private sealed class Actor:IAuditActorProvider
    {public AuditActor GetCurrent()=>new("System","publication-test",null);}
    private sealed class Media:IMediaStorageProvider
    {
        public byte[]? Content=[1,2,3,4];
        public Task<MediaStorageFileInfo?> GetFileInfoAsync(string path,CancellationToken ct=default)
            =>Task.FromResult<MediaStorageFileInfo?>(Content is null?null:new(){Path=path,Filename="test.jpg",
                SizeBytes=Content.LongLength,MimeType="image/jpeg"});
        public Task<Stream?> OpenReadAsync(string path,CancellationToken ct=default)
            =>Task.FromResult<Stream?>(Content is null?null:new MemoryStream(Content,false));
    }
    private sealed class Fixture:IAsyncDisposable
    {
        private readonly string path=Path.Combine(Path.GetTempPath(),$"akiba-pub-{Guid.NewGuid():N}.db");
        public Media Files{get;}=new();
        public SqliteConnectionFactory Factory=>new(path);
        public IGamePublicationService Service{get;private set;}=null!;
        public async Task<SqliteConnection> OpenAsync()
        {
            var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=path,ForeignKeys=true,Pooling=false}.ToString());
            await db.OpenAsync();return db;
        }
        public async Task InitializeAsync()
        {
            await using var db=await OpenAsync();
            await db.ExecuteAsync(ReadRepositoryFile("database/tests/fixtures/MvpE_PreSchema.sql"));
            await db.ExecuteAsync("""
                INSERT INTO SchemaMigrations VALUES('MVP-A-001','x'),('MVP-B-001','x');
                INSERT INTO GameModes(Id,Name,Tag,DateCreation,DateUpdated,Author) VALUES
                    (1,'Arcade','ARCADE','x','x','test'),(2,'Rush','AKIBA_RUSH','x','x','test'),(3,'Quest','AKIBA_QUEST','x','x','test');
                INSERT INTO Categories(Id,Name) VALUES(1,'Anime');
                INSERT INTO QuestionsAnswers(Id,Question,Answer,IdCategory,CreationDate,LastUpdateDate,Author)
                    VALUES(8,'Studio ?','Sunrise',1,'x','x','test');
                INSERT INTO QCMQuestion(Id,Question,CreationDate,LastUpdatedTDate,Author,IdCategory)
                    VALUES(7,'Vrai ou faux ?','x','x','test',1);
                INSERT INTO QCMAnswer(Id,Answer) VALUES(1,'Vrai'),(2,'Faux');
                INSERT INTO QCMQuizz(IdQCMQuestion,IdQCMAnswer,IsTrue) VALUES(7,1,'TRUE'),(7,2,'FALSE');
                INSERT INTO TypeMedia(Id,Name) VALUES(1,'Image');
                INSERT INTO Medias(Id,Filename,IdTypeMedia) VALUES(11,'test.jpg',1);
                INSERT INTO MediaQuizz(IdQuestionAnswer,IdMedia,TypeDisplay) VALUES(8,11,'BeforeQuestion');
                INSERT INTO Games(Id,Name,Author,IdGameMode) VALUES (10,'Arcade test','test',1),(11,'Rush test','test',2),(12,'Quest test','test',3);
                INSERT INTO GameDraftConfigurations(IdGame,SchemaVersion,CommonJson,ModeJson,LegacyCompatible) VALUES
                    (11,1,'{"minimumPlayers":2,"maximumPlayers":8,"sessionTimeLimitSeconds":1200}','{"board":{"turnTimeLimitSeconds":60},"objective":{}}',0),
                    (12,1,'{"minimumPlayers":2,"maximumPlayers":8,"sessionTimeLimitSeconds":1200}','{"board":{"turnTimeLimitSeconds":60},"objective":{"stages":[]}}',0);
                INSERT INTO GameRounds(Id,Position,IdGame) VALUES(20,1,10);
                INSERT INTO RoundQuestions(Id,Position,IdGameRound,IdQuestionAnswer) VALUES(30,1,20,8);
                INSERT INTO RoundQuestions(Id,Position,IdGameRound,IdQCMQuestion) VALUES(31,2,20,7);
                """);
            foreach(var name in new[]{"003_MvpE_Challenges.sql","004_MvpF1_Stages.sql","005_MvpF3_StageGeometry.sql",
                "006_MvpF4_BoardDesigner.sql","007_MvpF5_BoardNetwork.sql","008_MvpF6_BoardGameplay.sql",
                "009_MvpG_BoardMechanics.sql","010_MvpH_BoardRules.sql","011_MvpI_GamePublications.sql"})
                await db.ExecuteAsync(ReadRepositoryFile("database/migrations/"+name));
            Service=new GamePublicationRepository(new SqliteConnectionFactory(path),Files,new Actor());
        }
        public ValueTask DisposeAsync()
        {
            SqliteConnection.ClearAllPools();
            if(File.Exists(path))File.Delete(path);
            return ValueTask.CompletedTask;
        }
    }
    private static PublishGameRequest Request(GamePublicationReport r)=>new(){ExpectedFingerprint=r.Fingerprint!};
    [Fact]
    public async Task PublishedVersionFreezesContentAndBytesAndUsesMonotonicVersions()
    {
        await using var f=new Fixture();await f.InitializeAsync();
        var report=(await f.Service.ValidateAsync(10,Ct))!;
        Assert.True(report.CanPublish,string.Join("; ",report.Issues.Select(x=>x.Message)));
        Assert.Equal(2,report.Statistics.QuestionCount);
        Assert.Equal(1,report.Statistics.AssetCount);
        Assert.Empty((await f.Service.ListAsync(null,1,10,true,Ct)).Items);
        var first=await f.Service.PublishAsync(10,Request(report),Ct);
        Assert.True(first.Created);Assert.Equal(1L,first.Publication.Version);
        Assert.False((await f.Service.PublishAsync(10,Request(report),Ct)).Created);
        var file=(await f.Service.SnapshotAsync(10,1,Ct))!;
        Assert.Equal(first.Publication.SnapshotSha256,Convert.ToHexString(SHA256.HashData(file.Bytes)).ToLowerInvariant());
        using var root=JsonDocument.Parse(file.Bytes);
        Assert.Contains("Sunrise",Encoding.UTF8.GetString(file.Bytes));
        Assert.Contains(root.RootElement.GetProperty("questions").EnumerateArray(),
            x=>x.GetProperty("kind").GetString()=="QCM"&&x.GetProperty("answers")[0].GetProperty("isTrue").GetBoolean());
        var asset=(await f.Service.AssetAsync(10,1,"media-11",Ct))!;
        Assert.Equal(new byte[]{1,2,3,4},asset.Bytes);
        Assert.Null(await f.Service.AssetAsync(10,1,"media-999",Ct));
        await using var db=await f.OpenAsync();
        await db.ExecuteAsync("UPDATE QuestionsAnswers SET Answer='Nouvelle réponse' WHERE Id=8");
        f.Files.Content=[4,3,2,1];
        await Assert.ThrowsAsync<ApiConflictException>(()=>f.Service.PublishAsync(10,Request(report),Ct));
        var secondReport=(await f.Service.ValidateAsync(10,Ct))!;
        Assert.True(secondReport.CanPublish);
        Assert.NotEqual(report.Fingerprint,secondReport.Fingerprint);
        Assert.Equal(2L,(await f.Service.PublishAsync(10,Request(secondReport),Ct)).Publication.Version);
        Assert.Equal(file.Bytes,(await f.Service.SnapshotAsync(10,1,Ct))!.Bytes);
        Assert.Equal(asset.Bytes,(await f.Service.AssetAsync(10,1,"media-11",Ct))!.Bytes);
        Assert.Equal(new byte[]{4,3,2,1},(await f.Service.AssetAsync(10,2,"media-11",Ct))!.Bytes);
        Assert.Equal(2L,(await f.Service.ListAsync(10,1,10,false,Ct)).TotalCount);
        Assert.Single((await f.Service.ListAsync(10,1,10,true,Ct)).Items);
        await db.ExecuteAsync("UPDATE Games SET IsArchived=1,DraftRevision=DraftRevision+1 WHERE Id=10");
        Assert.Empty((await f.Service.ListAsync(10,1,10,true,Ct)).Items);
        Assert.NotNull(await f.Service.SnapshotAsync(10,1,Ct));
        Assert.False((await f.Service.ValidateAsync(10,Ct))!.CanPublish);
        Assert.Equal(2L,await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM AuditEvents WHERE json_extract(DetailsJson,'$.operation')='PublishGame'"));
    }

    [Fact]
    public async Task MissingMediaAndIncompleteBoardModesBlockPublication()
    {
        await using var f=new Fixture();await f.InitializeAsync();
        f.Files.Content=null;
        var report=(await f.Service.ValidateAsync(10,Ct))!;
        Assert.False(report.CanPublish);
        Assert.Contains(report.Issues,x=>x.Code=="MEDIA_MISSING");
        await Assert.ThrowsAsync<ApiConflictException>(()=>f.Service.PublishAsync(10,new(){ExpectedFingerprint=new string('a',64)},Ct));
        foreach(long id in new long[]{11,12})
        {
            var board=(await f.Service.ValidateAsync(id,Ct))!;
            Assert.False(board.CanPublish);
            Assert.Contains(board.Issues,x=>x.Code=="GAMEPLAY_NOT_SAVED"||x.Code=="BOARD_INCOMPLETE");
        }
        Assert.Empty((await f.Service.ListAsync(null,1,10,false,Ct)).Items);
    }

    [Fact]
    public async Task AuditFailureRollsBackVersionAndAllNewMedia()
    {
        await using var f=new Fixture();await f.InitializeAsync();
        var report=(await f.Service.ValidateAsync(10,Ct))!;
        Assert.True(report.CanPublish);
        await using var db=await f.OpenAsync();
        await db.ExecuteAsync("CREATE TRIGGER FailAudit BEFORE INSERT ON AuditEvents BEGIN SELECT RAISE(ABORT,'test'); END;");
        await Assert.ThrowsAsync<SqliteException>(()=>f.Service.PublishAsync(10,Request(report),Ct));
        foreach(var table in new[]{"PublishedGameVersions","PublishedGameAssets","PublishedAssetBlobs"})
            Assert.Equal(0L,await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM "+table));
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ValidBoardModePublishesGeometryBankRulesAndMedia(bool quest)
    {
        var path=Environment.GetEnvironmentVariable("AKIBA_MVP_F3_STAGE_ZIP");
        if(string.IsNullOrEmpty(path))return; // Qualification script always supplies this reference.
        await using var f=new Fixture();await f.InitializeAsync();
        var actor=new Actor();
        var stages=new StageService(new StageRepository(f.Factory,actor));
        var geometry=new StageGeometryService(new StageGeometryRepository(f.Factory),stages);
        var layouts=new BoardLayoutService(new BoardLayoutRepository(f.Factory),geometry,stages,actor);
        await using var archive=File.OpenRead(path);
        var imported=await stages.ImportAsync(archive,Ct);
        var layout=await layouts.CreateAsync(new(){IdGeometry=imported.Geometry!.Geometry.Id,Name="Publication test"},Ct);
        var surface=layout.Geometry.Manifest.Surfaces.First(x=>x.PlacementAllowed&&x.TraversalAllowed&&x.Width>=20&&x.Depth>=20);
        var cells=new List<BoardCellInput>();
        for(int i=0;i<4;i++)cells.Add(new(){CellId=Guid.NewGuid().ToString("D"),SurfaceId=surface.Id,
            U=(i==0||i==3) ? .25 : .75,V=i<2 ? .25 : .75,RotationDegrees=0,Label="Case "+i,
            Role=i==0?"Start":quest&&i==3?"Finish":"Normal"});
        // Bidirectional cycle: no dead ends or immediate forced backtracking.
        var links=Enumerable.Range(0,4).Select(i=>new BoardLinkInput{LinkId=Guid.NewGuid().ToString("D"),
            FromCellId=cells[i].CellId,ToCellId=cells[(i+1)%4].CellId,Bidirectional=true,Steps=[]}).ToList();
        var saved=await layouts.SaveAsync(layout.Draft.Board.Id,new(){ExpectedRevision=1,Name="Publication test",
            Cells=cells,Grids=[],Network=new(){DefaultDiameter=2,Links=links}},Ct);
        long gameId=quest?12:11;
        await using(var db=await f.OpenAsync())
        {
            await db.ExecuteAsync("""
                INSERT INTO Challenges(Id,TypeCode,Name,IdQuestionAnswer,ConfigurationJson,Author,CreatedAtUtc,UpdatedAtUtc)
                    VALUES(1,'QUESTION_ANSWER','Question libre',8,'{}','test','x','x');
                INSERT INTO Challenges(Id,TypeCode,Name,IdQCMQuestion,ConfigurationJson,Author,CreatedAtUtc,UpdatedAtUtc)
                    VALUES(2,'QCM_SINGLE','Question QCM',7,'{}','test','x','x');
                INSERT INTO ChallengeModes VALUES(1,'QUESTION_ANSWER',2),(1,'QUESTION_ANSWER',3),(2,'QCM_SINGLE',2),(2,'QCM_SINGLE',3);
                """);
            if(quest)await db.ExecuteAsync("""
                UPDATE GameDraftConfigurations SET ModeJson='{"board":{"turnTimeLimitSeconds":60},"objective":{"stages":[{"id":"collect1","kind":"collect"},{"id":"unlock1","kind":"unlock"}]}}'
                WHERE IdGame=12;
                """);
        }
        var gameplay=new BoardGameplayService(new BoardGameplayRepository(f.Factory),actor);
        var rules=new BoardRuleService(new BoardRuleRepository(f.Factory),actor);
        var gp=await gameplay.SaveAsync(gameId,new(){IdBoard=saved.Draft.Board.Id,ExpectedBoardRevision=saved.Draft.Board.Revision,
            ExpectedGameRevision=1,ExpectedRevision=0,Configuration=new(){
                Cells=[new(){CellId=cells[1].CellId,Kind="Challenge",ChallengeIds=[1,2],Exhaustion="Bank"}],
                QuestionBank=new(){ChallengeIds=[1,2]},
                QuestBindings=quest ? [new(){StageId="collect1",CellId=cells[1].CellId,TokenCode="KEY"},
                    new(){StageId="unlock1",CellId=cells[2].CellId,TokenCode="KEY"}] : []
            }},Ct);
        Assert.NotNull(gp.Saved);
        await rules.SaveAsync(gameId,new(){ExpectedGameRevision=1,ExpectedBoardId=saved.Draft.Board.Id,
            ExpectedBoardRevision=saved.Draft.Board.Revision,ExpectedGameplayRevision=gp.Saved!.Revision,ExpectedRevision=0,
            Configuration=new(){
                Turns=new(){RollTimeoutSeconds=10,JunctionTimeoutSeconds=10,ChallengeTimeoutSeconds=20,InterceptionTimeoutSeconds=10},
                Inventory=new(){ObjectPool=[new(){Code="SECOND_DIE",Revision=1}]},
                Economy=new(){DefaultDifficulty=5},
                Duels=new(){ChallengeIds=[1,2]},
                RushFinale=quest?null:new(),
                QuestProgress=quest?new(){ArrivalRewardsByRank=[800,700,600,500,400,300,200,100]}:null
            }},Ct);
        var report=(await f.Service.ValidateAsync(gameId,Ct))!;
        Assert.True(report.CanPublish,string.Join("; ",report.Issues.Select(x=>x.Message)));
        Assert.Equal(4,report.Statistics.CellCount);
        Assert.Equal(2,report.Statistics.QuestionCount);
        Assert.Equal(2,report.Statistics.AssetCount);
        var published=await f.Service.PublishAsync(gameId,Request(report),Ct);
        using var snapshot=JsonDocument.Parse((await f.Service.SnapshotAsync(gameId,published.Publication.Version,Ct))!.Bytes);
        var board=snapshot.RootElement.GetProperty("board");
        Assert.Equal(4,board.GetProperty("layout").GetProperty("cells").GetArrayLength());
        Assert.Equal(4,board.GetProperty("layout").GetProperty("paths").GetArrayLength());
        Assert.Equal(1,board.GetProperty("mechanics").GetArrayLength());
        Assert.Equal(quest?cells[3].CellId:null,board.GetProperty("finishCellId").GetString());
        Assert.NotNull(await f.Service.AssetAsync(gameId,1,"stage-map",Ct));

        // J2: naming/session changes advance linked drafts under real F6/H triggers.
        var games=new MultimodeGameRepository(f.Factory,new AkibaQuiz.Infrastructure.Auditing.AuditTrail(actor));
        var current=(await games.GetByIdAsync(gameId,Ct))!;
        var edit=new AkibaQuiz.Contracts.Requests.SaveMultimodeGameRequest{
            Name="Publication J2",ModeTag=current.Game.ModeTag,ExpectedDraftRevision=1,
            Common=current.Common,Rush=current.Rush,Quest=current.Quest};
        edit.Common.SessionTimeLimitSeconds=1800;
        var game2=await games.SaveAsync(gameId,edit,"publication-test",Ct);
        Assert.Equal(2L,game2.Game.DraftRevision);
        var gp2=(await gameplay.GetAsync(gameId,null,Ct))!;
        var rules2=(await rules.GetAsync(gameId,Ct))!;
        Assert.False(gp2.NeedsRebase);Assert.False(rules2.NeedsRebase);
        Assert.Equal(2L,gp2.Saved!.Revision);Assert.Equal(2L,rules2.Saved!.Revision);
        Assert.Equal(2L,rules2.Saved.GameplayRevision);
        await Assert.ThrowsAsync<ApiConflictException>(()=>games.SaveAsync(gameId,edit,"publication-test",Ct));
        Assert.True((await f.Service.ValidateAsync(gameId,Ct))!.CanPublish);
        var savedRequest=new SaveBoardGameplayRequest{
            IdBoard=gp2.Board!.Id,ExpectedBoardRevision=gp2.Board.Revision,ExpectedGameRevision=2,
            ExpectedRevision=2,Configuration=gp2.Saved.Configuration with{
                Cells=[gp2.Saved.Configuration.Cells.Single() with{ChallengeIds=[1,1]}]}};
        var invalid=await gameplay.SaveAsync(gameId,savedRequest,Ct);
        var blocked=(await f.Service.ValidateAsync(gameId,Ct))!;
        Assert.False(blocked.CanPublish);
        var issue=Assert.Single(blocked.Issues.Where(x=>x.Code=="DISTINCT_QUESTIONS"));
        Assert.Equal(cells[1].CellId,issue.CellId);Assert.Contains("Case 1",issue.Message);
        Assert.DoesNotContain(cells[1].CellId,issue.Message);
        Assert.Equal(1,issue.ActualCount);Assert.Equal(2,issue.RequiredCount);
        Assert.False((await rules.GetAsync(gameId,Ct))!.NeedsRebase);
        await gameplay.SaveAsync(gameId,savedRequest with{
            ExpectedRevision=invalid.Saved!.Revision,Configuration=gp2.Saved.Configuration},Ct);
        Assert.True((await f.Service.ValidateAsync(gameId,Ct))!.CanPublish);
        var unchanged=(await f.Service.SnapshotAsync(gameId,published.Publication.Version,Ct))!.Bytes;
        using var unchangedDocument=JsonDocument.Parse(unchanged);
        Assert.Equal(snapshot.RootElement.GetRawText(),unchangedDocument.RootElement.GetRawText());

        // A genuine structural change is never auto-associated.
        edit.ExpectedDraftRevision=2;
        if(quest)edit.Quest!.Objective.Stages[0].Id="collect2";
        else edit.Rush!.Board.BoardLayoutVersionId=99;
        await games.SaveAsync(gameId,edit,"publication-test",Ct);
        Assert.True((await gameplay.GetAsync(gameId,null,Ct))!.NeedsRebase);
        Assert.True((await rules.GetAsync(gameId,Ct))!.NeedsRebase);

    }

}
