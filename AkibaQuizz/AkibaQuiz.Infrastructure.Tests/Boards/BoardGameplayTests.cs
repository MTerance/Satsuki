using AkibaQuiz.Application.Auditing;
using AkibaQuiz.Application.Interfaces;
using AkibaQuiz.Application.Services;
using AkibaQuiz.Contracts;
using AkibaQuiz.Contracts.Models.Boards;
using AkibaQuiz.Infrastructure.Database;
using AkibaQuiz.Infrastructure.Repositories;
using Dapper;
using Microsoft.Data.Sqlite;
using Xunit;

namespace AkibaQuiz.Infrastructure.Tests.Boards;

public sealed class BoardGameplayTests
{
    private static readonly CancellationToken Ct=CancellationToken.None;
    private const string Cell="c8a83fd5-127c-4734-9fbe-5a9001a30bb1";
    private const string Start="c8a83fd5-127c-4734-9fbe-5a9001a30bb2";
    private const string Finish="c8a83fd5-127c-4734-9fbe-5a9001a30bb3";
    private sealed class Actor:IAuditActorProvider
    {public AuditActor GetCurrent()=>new("System","f6-test",null);}
    private static string Migration(string name="008_MvpF6_BoardGameplay.sql")
    {
        for(var dir=new DirectoryInfo(AppContext.BaseDirectory);dir is not null;dir=dir.Parent)
        {
            var path=Path.Combine(dir.FullName,Path.Combine("database","migrations",name));
            if(File.Exists(path))return File.ReadAllText(path);
        }
        throw new FileNotFoundException("Migration F6 absente.");
    }
    private sealed class Fixture:IAsyncDisposable
    {
        private readonly string path=Path.Combine(Path.GetTempPath(),$"akiba-f6-{Guid.NewGuid():N}.db");
        public IBoardGameplayService Service{get;private set;}=null!;
        public IBoardMechanicService Mechanics{get;private set;}=null!;
        public async Task<SqliteConnection> OpenAsync()
        {
            var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=path,ForeignKeys=true,Pooling=false}.ToString());
            await db.OpenAsync();return db;
        }
        public async Task InitializeAsync()
        {
            await using var db=await OpenAsync();
            // Minimal historical schema projection for isolated repository tests.
            await db.ExecuteAsync("""
                CREATE TABLE SchemaMigrations(Id TEXT PRIMARY KEY,AppliedAtUtc TEXT NOT NULL);
                INSERT INTO SchemaMigrations VALUES('MVP-A-001','x'),('MVP-B-001','x'),('MVP-E-001','x'),
                    ('MVP-F1-001','x'),('MVP-F3-001','x'),('MVP-F4-001','x'),('MVP-F5-001','x');
                CREATE TABLE GameModes(Id INTEGER PRIMARY KEY,Tag TEXT NOT NULL);
                INSERT INTO GameModes VALUES(1,'ARCADE'),(2,'AKIBA_RUSH'),(3,'AKIBA_QUEST');
                CREATE TABLE Games(Id INTEGER PRIMARY KEY,Name TEXT,IdGameMode INTEGER REFERENCES GameModes(Id),DraftRevision INTEGER,IsArchived INTEGER);
                INSERT INTO Games VALUES(1,'Arcade',1,1,0),(2,'Rush',2,1,0),(3,'Quest',3,1,0);
                CREATE TABLE GameDraftConfigurations(IdGame INTEGER PRIMARY KEY REFERENCES Games(Id),ModeJson TEXT);
                INSERT INTO GameDraftConfigurations VALUES(1,NULL),(2,'{}'),(3,'{"board":{},"objective":{"stages":[{"id":"collect1","kind":"collect"},{"id":"unlock1","kind":"unlock"}]}}');
                CREATE TABLE BoardLayouts(Id INTEGER PRIMARY KEY,Name TEXT,Revision INTEGER);
                INSERT INTO BoardLayouts VALUES(1,'Board',1);
                CREATE TABLE BoardLayoutCells(IdBoard INTEGER REFERENCES BoardLayouts(Id),CellId TEXT,Label TEXT,Role TEXT,SurfaceId TEXT,PRIMARY KEY(IdBoard,CellId));
                INSERT INTO BoardLayoutCells VALUES(1,@Cell,'Case','Normal','surface'),(1,@Start,'Start','Start','surface'),
                    (1,@Finish,'Finish','Finish','surface');
                CREATE TABLE Challenges(Id INTEGER PRIMARY KEY,Name TEXT,IsArchived INTEGER);
                INSERT INTO Challenges VALUES(1,'Challenge compatible',0),(2,'Arcade only',0),(3,'Archived',1);
                CREATE TABLE ChallengeModes(IdChallenge INTEGER REFERENCES Challenges(Id),IdGameMode INTEGER REFERENCES GameModes(Id));
                INSERT INTO ChallengeModes VALUES(1,2),(1,3),(2,1),(3,2);
                CREATE TABLE Categories(Id INTEGER PRIMARY KEY,Name TEXT);
                INSERT INTO Categories VALUES(1,'Anime');
                CREATE TABLE AuditEvents(Id INTEGER PRIMARY KEY,OccurredAtUtc TEXT,EntityType TEXT,EntityId INTEGER,Action TEXT,
                    ActorType TEXT,ActorId TEXT,CorrelationId TEXT,DetailsJson TEXT);
                """,new{Cell,Start,Finish});
            await db.ExecuteAsync(Migration());
            await db.ExecuteAsync(Migration("009_MvpG_BoardMechanics.sql"));
            Service=new BoardGameplayService(new BoardGameplayRepository(new SqliteConnectionFactory(path)),new Actor());
            Mechanics=new BoardMechanicService(new BoardMechanicRepository(new SqliteConnectionFactory(path)),new Actor());
        }
        public ValueTask DisposeAsync()
        {SqliteConnection.ClearAllPools();if(File.Exists(path))File.Delete(path);return ValueTask.CompletedTask;}
    }
    private static SaveBoardGameplayRequest Request(long revision=0,long boardRev=1,long gameRev=1,bool rebase=false)
        =>new(){IdBoard=1,ExpectedBoardRevision=boardRev,ExpectedGameRevision=gameRev,ExpectedRevision=revision,
            ConfirmRebase=rebase,Configuration=new(){Cells=[new(){CellId=Cell,Kind="Challenge",ChallengeIds=[1,1],Exhaustion="Repeat"}]}};
    [Fact]
    public async Task IndependentDraftsAndOrderedSequence()
    {
        await using var f=new Fixture();await f.InitializeAsync();
        Assert.Null((await f.Service.GetAsync(2,null,Ct))!.Saved);
        var a=await f.Service.SaveAsync(2,Request(),Ct);
        Assert.Equal(1L,a.Saved!.Revision);Assert.Equal(new long[]{1,1},a.Saved.Configuration.Cells.Single().ChallengeIds);
        var b=await f.Service.SaveAsync(3,Request() with{Configuration=new(){Cells=[new(){CellId=Cell,Kind="Bonus",Effect=new(){Code="ADD_POINTS",Amount=50}}],
            QuestBindings=[new(){StageId="collect1",CellId=Cell,TokenCode="KEY"},new(){StageId="unlock1",CellId=Cell,TokenCode="KEY"}]}},Ct);
        Assert.Equal(1L,b.Saved!.Revision);Assert.Equal("Bonus",b.Saved.Configuration.Cells.Single().Kind);
        Assert.Equal("Challenge",(await f.Service.GetAsync(2,null,Ct))!.Saved!.Configuration.Cells.Single().Kind);
        await using var db=await f.OpenAsync();
        Assert.Equal(2L,await db.ExecuteScalarAsync<long>("SELECT count(*) FROM AuditEvents WHERE json_extract(DetailsJson,'$.operation')='BoardGameplay'"));
        Assert.Equal(1L,await db.ExecuteScalarAsync<long>("SELECT Revision FROM BoardLayouts WHERE Id=1"));
    }
    [Fact]
    public async Task RejectInvalidModeEffectsRolesAndReferences()
    {
        await using var f=new Fixture();await f.InitializeAsync();
        await Assert.ThrowsAsync<ApiValidationException>(()=>f.Service.SaveAsync(1,Request(),Ct));
        foreach(var c in new BoardCellGameplay[]{
            new(){CellId=Cell,Kind="Challenge",ChallengeIds=[2]},new(){CellId=Cell,Kind="Challenge",ChallengeIds=[3]},
            new(){CellId=Start,Kind="Bonus",Effect=new(){Code="ADD_POINTS",Amount=1}},
            new(){CellId=Cell,Kind="Malus",Effect=new(){Code="FORCE_CATEGORY",CategoryId=999}},
            new(){CellId=Cell,Kind="Malus",Effect=new(){Code="FORCE_DIFFICULTY",Amount=11}},
            new(){CellId=Cell,Kind="Bonus",Effect=new(){Code="LOSE_POINTS",Amount=1}}})
            await Assert.ThrowsAsync<ApiValidationException>(()=>f.Service.SaveAsync(2,Request() with{Configuration=new(){Cells=[c]}},Ct));
        await Assert.ThrowsAsync<ApiValidationException>(()=>f.Service.SaveAsync(3,Request() with{Configuration=new(){Cells=[new(){CellId=Finish,Kind="Bonus",Effect=new(){Code="ADD_POINTS",Amount=1}}]}},Ct));
        var page=await f.Service.ChoicesAsync(2,null,1,Ct);
        Assert.Single(page.Items);Assert.Equal(1L,page.Items[0].Id);
    }
    [Fact]
    public async Task RejectConcurrentWritesAndRequireExplicitRebase()
    {
        await using var f=new Fixture();await f.InitializeAsync();
        await f.Service.SaveAsync(2,Request(),Ct);
        await Assert.ThrowsAsync<ApiConflictException>(()=>f.Service.SaveAsync(2,Request(),Ct));
        await using var db=await f.OpenAsync();
        await db.ExecuteAsync("UPDATE BoardLayouts SET Revision=2; DELETE FROM BoardLayoutCells WHERE CellId=@Cell",new{Cell});
        Assert.True((await f.Service.GetAsync(2,null,Ct))!.NeedsRebase);
        await Assert.ThrowsAsync<ApiConflictException>(()=>f.Service.SaveAsync(2,Request(1),Ct));
        await Assert.ThrowsAsync<ApiConflictException>(()=>f.Service.SaveAsync(2,Request(1,2),Ct));
        await Assert.ThrowsAsync<ApiValidationException>(()=>f.Service.SaveAsync(2,Request(1,2,rebase:true),Ct));
        var result=await f.Service.SaveAsync(2,Request(1,2,rebase:true) with{Configuration=new()},Ct);
        Assert.False(result.NeedsRebase);Assert.Equal(2L,result.Saved!.Revision);
        await db.ExecuteAsync("UPDATE Games SET DraftRevision=2 WHERE Id=2");
        Assert.True((await f.Service.GetAsync(2,null,Ct))!.NeedsRebase);
    }
    [Fact]
    public async Task AuditRollbackAndDynamicArchiveValidation()
    {
        await using var f=new Fixture();await f.InitializeAsync();
        await f.Service.SaveAsync(2,Request(),Ct);
        await using var db=await f.OpenAsync();
        await db.ExecuteAsync("CREATE TRIGGER FailAudit BEFORE INSERT ON AuditEvents BEGIN SELECT RAISE(ABORT,'test'); END;");
        await Assert.ThrowsAsync<SqliteException>(()=>f.Service.SaveAsync(2,Request(1) with{Configuration=new()},Ct));
        Assert.Equal(1L,(await f.Service.GetAsync(2,null,Ct))!.Saved!.Revision);
        await db.ExecuteAsync("DROP TRIGGER FailAudit; UPDATE Challenges SET IsArchived=1 WHERE Id=1");
        Assert.Contains((await f.Service.GetAsync(2,null,Ct))!.Issues,s=>s.Contains("archivée"));
        await Assert.ThrowsAsync<ApiValidationException>(()=>f.Service.SaveAsync(2,Request(1),Ct));
        await db.ExecuteAsync("UPDATE Games SET IsArchived=1 WHERE Id=2");
        await Assert.ThrowsAsync<ApiConflictException>(()=>f.Service.SaveAsync(2,Request(1) with{Configuration=new()},Ct));
    }

    private static SaveBoardMechanicRequest Change(BoardMechanicDefinition d,MechanicConfiguration? configuration=null)
        =>new(){ExpectedRevision=d.Revision,Kind=d.Kind,Type=d.Type,Name=d.Name,Description=d.Description,
            IsArchived=d.IsArchived,Configuration=configuration??d.Configuration};
    private static BoardGameplayConfiguration CatalogCell(string code,long revision=1,string kind="Bonus")
        =>new(){Cells=[new(){CellId=Cell,Kind=kind,Effect=new(){Code="CATALOG",Catalog=new(){Code=code,Revision=revision}}}]};
    [Fact]
    public async Task MechanicsSeedCatalogAndIncompleteReferences()
    {
        await using var f=new Fixture();await f.InitializeAsync();
        var result=await f.Mechanics.ListAsync(null,null,true,Ct);
        Assert.Equal(9,result.Items.Count(x=>x.Kind=="Object"));
        Assert.Equal(2,result.Items.Count(x=>x.Kind=="Bonus"));
        Assert.Equal(4,result.Items.Count(x=>x.Kind=="Malus"));
        Assert.Equal(14,result.Items.Count(x=>x.Kind=="Event"));
        var category=result.Items.Single(x=>x.Code=="MALUS_CATEGORY");
        Assert.False(category.IsSelectable);
        var ready=await f.Mechanics.SaveAsync(category.Code,Change(category,category.Configuration with{CategoryIds=[1]}),Ct);
        Assert.True(ready.IsSelectable);
        var quiz=result.Items.Single(x=>x.Code=="GRAND_QUIZ");
        Assert.False(quiz.IsSelectable);
        await Assert.ThrowsAsync<ApiValidationException>(()=>f.Mechanics.SaveAsync(quiz.Code,
            Change(quiz,quiz.Configuration with{ChallengeIds=[2]}),Ct));
        var configured=await f.Mechanics.SaveAsync(quiz.Code,Change(quiz,quiz.Configuration with{ChallengeIds=[1]}),Ct);
        Assert.True(configured.IsSelectable);
        Assert.Equal(2L,configured.Revision);
        Assert.Equal(2,(await f.Mechanics.HistoryAsync(quiz.Code,Ct)).Count);
        await using var db=await f.OpenAsync();await db.ExecuteAsync("UPDATE Challenges SET IsArchived=1 WHERE Id=1");
        Assert.False((await f.Mechanics.GetAsync(quiz.Code,Ct))!.IsSelectable);
    }
    [Fact]
    public async Task BoardCatalogReferencesModeRevisionAndArchive()
    {
        await using var f=new Fixture();await f.InitializeAsync();
        var save=await f.Service.SaveAsync(2,Request() with{Configuration=CatalogCell("BONUS_POINTS")},Ct);
        Assert.Equal(1L,save.Saved!.Revision);
        var bonus=(await f.Mechanics.GetAsync("BONUS_POINTS",Ct))!;
        var changed=await f.Mechanics.SaveAsync(bonus.Code,Change(bonus,bonus.Configuration with
            {Numbers=new(){["Points"]=25}}),Ct);
        Assert.Equal(2L,changed.Revision);
        Assert.Contains((await f.Service.GetAsync(2,null,Ct))!.Issues,s=>s.Contains("révision modifiée"));
        await Assert.ThrowsAsync<ApiValidationException>(()=>f.Service.SaveAsync(2,Request(1) with{Configuration=CatalogCell("BONUS_POINTS")},Ct));
        await f.Service.SaveAsync(2,Request(1) with{Configuration=CatalogCell("BONUS_POINTS",2)},Ct);
        var rushOnly=await f.Mechanics.SaveAsync(bonus.Code,Change(changed,changed.Configuration with{ModeTags=["AKIBA_RUSH"]}),Ct);
        await Assert.ThrowsAsync<ApiValidationException>(()=>f.Service.SaveAsync(3,Request() with{Configuration=CatalogCell("BONUS_POINTS",rushOnly.Revision)},Ct));
        await f.Mechanics.SaveAsync(bonus.Code,Change(rushOnly) with{IsArchived=true},Ct);
        Assert.DoesNotContain((await f.Service.GetAsync(2,null,Ct))!.Mechanics,x=>x.Code==bonus.Code);
    }
    [Fact]
    public async Task EventScopeTriggersGlobalBindingAndRevisionAuditRollback()
    {
        await using var f=new Fixture();await f.InitializeAsync();
        var gift=(await f.Mechanics.GetAsync("CADEAU_MOMO",Ct))!;
        var cfg=gift.Configuration with{Trigger=gift.Configuration.Trigger! with
            {Sources=["Manual","Random"],RandomChancePercent=25,Logic="Any",
             Conditions=[new(){Metric="TurnNumber",Operator="Gte",Value=3}]}};
        var variant=await f.Mechanics.SaveAsync("GIFT_VARIANT",Change(gift,cfg) with{ExpectedRevision=0},Ct);
        Assert.True(variant.IsSelectable);
        await Assert.ThrowsAsync<ApiValidationException>(()=>f.Service.SaveAsync(2,Request() with
            {Configuration=CatalogCell("GIFT_VARIANT",1,"Event")},Ct));
        await f.Service.SaveAsync(2,Request() with{Configuration=new(){EnabledEvents=[new(){Code="GIFT_VARIANT",Revision=1}]}},Ct);
        await Assert.ThrowsAsync<ApiConflictException>(()=>f.Mechanics.SaveAsync("GIFT_VARIANT",Change(variant) with{ExpectedRevision=0},Ct));
        await Assert.ThrowsAsync<ApiValidationException>(()=>f.Mechanics.SaveAsync("GIFT_VARIANT",Change(variant,
            cfg with{Trigger=cfg.Trigger! with{RandomChancePercent=0}}),Ct));
        await using var db=await f.OpenAsync();
        await db.ExecuteAsync("CREATE TRIGGER FailGHistory BEFORE INSERT ON BoardMechanicRevisions BEGIN SELECT RAISE(ABORT,'test'); END;");
        await Assert.ThrowsAsync<SqliteException>(()=>f.Mechanics.SaveAsync("GIFT_VARIANT",Change(variant),Ct));
        Assert.Equal(1L,(await f.Mechanics.GetAsync("GIFT_VARIANT",Ct))!.Revision);
        Assert.Single(await f.Mechanics.HistoryAsync("GIFT_VARIANT",Ct));
    }
}

