using System.Data;
using System.Text.Json;
using System.Text.Json.Serialization;
using AkibaQuiz.Application.Auditing;
using AkibaQuiz.Application.Interfaces;
using AkibaQuiz.Application.Validation;
using AkibaQuiz.Contracts;
using AkibaQuiz.Contracts.Models;
using AkibaQuiz.Contracts.Models.Boards;
using AkibaQuiz.Contracts.Models.Games;
using AkibaQuiz.Infrastructure.Auditing;
using AkibaQuiz.Infrastructure.Database;
using Dapper;
using Microsoft.Data.Sqlite;

namespace AkibaQuiz.Infrastructure.Repositories;

public sealed class BoardGameplayRepository(SqliteConnectionFactory factory):IBoardGameplayRepository
{
    private static readonly JsonSerializerOptions JsonOptions=new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,
        Converters={new JsonStringEnumConverter(JsonNamingPolicy.CamelCase,allowIntegerValues:false)}
    };
    private sealed class GameRow
    {
        public long Id{get;set;} public string Name{get;set;}="";
        public string ModeTag{get;set;}=""; public long DraftRevision{get;set;}
        public bool IsArchived{get;set;} public long IdGameMode{get;set;}
        public string? ModeJson{get;set;}
        public BoardGameplayGame Model()=>new(Id,Name,ModeTag,DraftRevision,IsArchived);
    }
    private sealed class DraftRow
    {
        public long IdGame{get;set;} public long IdBoard{get;set;} public long BoardRevision{get;set;}
        public long GameRevision{get;set;} public long Revision{get;set;} public int SchemaVersion{get;set;}
        public string ConfigurationJson{get;set;}=""; public string UpdatedAtUtc{get;set;}="";
    }
    private static CommandDefinition Cmd(string sql,object? args,IDbTransaction tx,CancellationToken ct)
        =>new(sql,args,tx,cancellationToken:ct);
    private static Task<GameRow?> GameAsync(SqliteConnection db,IDbTransaction tx,long id,CancellationToken ct)
        =>db.QuerySingleOrDefaultAsync<GameRow>(Cmd("""
            SELECT g.Id,g.Name,g.DraftRevision,g.IsArchived,g.IdGameMode,m.Tag AS ModeTag,d.ModeJson
            FROM Games g JOIN GameModes m ON m.Id=g.IdGameMode
            LEFT JOIN GameDraftConfigurations d ON d.IdGame=g.Id
            WHERE g.Id=@id
            """,new{id},tx,ct));
    private static async Task<(HashSet<long> challenges,HashSet<long> categories)> ReferencesAsync(
        SqliteConnection db,IDbTransaction tx,long idGame,BoardGameplayConfiguration config,CancellationToken ct)
    {
        var ids=JsonSerializer.Serialize(config.Cells.SelectMany(c=>c.ChallengeIds).Concat(config.QuestionBank?.ChallengeIds??[]).Distinct());
        var cats=JsonSerializer.Serialize(config.Cells.Select(c=>c.Effect?.CategoryId).OfType<long>().Distinct());
        var allowed=await db.QueryAsync<long>(Cmd("""
            SELECT c.Id FROM Challenges c JOIN ChallengeModes cm ON cm.IdChallenge=c.Id
            JOIN Games g ON g.IdGameMode=cm.IdGameMode AND g.Id=@idGame
            WHERE c.IsArchived=0 AND c.Id IN(SELECT value FROM json_each(@ids))
            """,new{idGame,ids},tx,ct));
        var categories=await db.QueryAsync<long>(Cmd("""
            SELECT Id FROM Categories WHERE Id IN(SELECT value FROM json_each(@cats))
            """,new{cats},tx,ct));
        return (allowed.ToHashSet(),categories.ToHashSet());
    }
    private static async Task<IReadOnlyList<BoardBankEntry>> EntriesAsync(SqliteConnection db,IDbTransaction tx,BoardGameplayConfiguration cfg,CancellationToken ct)
    {
        var ids=JsonSerializer.Serialize(cfg.Cells.SelectMany(x=>x.ChallengeIds).Concat(cfg.QuestionBank?.ChallengeIds??[]).Distinct());
        var entries=await db.QueryAsync<BoardBankEntry>(Cmd("""
            SELECT c.Id,c.Name,c.TypeCode,COALESCE(c.IdQuestionAnswer,b.IdQuestionAnswer) AS IdQuestionAnswer,
                COALESCE(c.IdQCMQuestion,b.IdQCMQuestion) AS IdQCMQuestion
            FROM Challenges c LEFT JOIN Challenges b ON b.Id=c.BaseChallengeId
            WHERE c.Id IN(SELECT value FROM json_each(@ids))
            ORDER BY c.Name COLLATE NOCASE,c.Id
            """,new{ids},tx,ct));
        return entries.ToList();
    }
    private static List<string> BankEventIssues(BoardGameplayConfiguration cfg,IReadOnlyList<BoardBankEntry> entries,
        ISet<long> allowed,IReadOnlyList<BoardMechanicDefinition> catalog)
    {
        if(cfg.EventBankReferences is not {Count:>0} bankEvents)return [];
        var ids=(cfg.QuestionBank?.ChallengeIds??[]).ToHashSet();
        int distinct=entries.Where(x=>ids.Contains(x.Id)&&allowed.Contains(x.Id))
            .Select(x=>x.IdQuestionAnswer.HasValue?("QA",x.IdQuestionAnswer.Value):
                x.IdQCMQuestion.HasValue?("QCM",x.IdQCMQuestion.Value):("CH",x.Id)).Distinct().Count();
        var issues=new List<string>();
        foreach(var reference in bankEvents)
        {
            var d=catalog.SingleOrDefault(x=>x.Code==reference.Code&&x.Revision==reference.Revision);
            if(d is not null&&BoardMechanicRules.AcceptsBank(d)&&distinct<BoardMechanicRules.MinimumBankSize(d))
                issues.Add($"Événement {reference.Code} : banque insuffisante en questions distinctes.");
        }
        return issues;
    }
    internal static async Task<BoardGameplayEditor?> LoadAsync(SqliteConnection db,IDbTransaction tx,long idGame,long? idBoard,CancellationToken ct)
    {
        var game=await GameAsync(db,tx,idGame,ct);
        if(game is null)return null;
        if(!BoardGameplayRules.IsBoardMode(game.ModeTag))throw new ApiValidationException("Seuls Rush et Quest utilisent un plateau.");
        var row=await db.QuerySingleOrDefaultAsync<DraftRow>(Cmd("SELECT * FROM BoardGameplayDrafts WHERE IdGame=@idGame",new{idGame},tx,ct));
        BoardGameplayDraft? saved=null;
        List<BoardGameplayQuestStage> stages=[];
        try
        {
            if(row is not null)
            {
                if(row.SchemaVersion!=1)throw new ApiConflictException("Version de configuration inconnue.");
                var config=JsonSerializer.Deserialize<BoardGameplayConfiguration>(row.ConfigurationJson,JsonOptions)
                    ??throw new ApiConflictException("Configuration absente.");
                BoardGameplayRules.ValidateRequest(new(){IdBoard=row.IdBoard,ExpectedBoardRevision=row.BoardRevision,
                    ExpectedGameRevision=row.GameRevision,ExpectedRevision=row.Revision,Configuration=config});
                saved=new(row.IdGame,row.IdBoard,row.BoardRevision,row.GameRevision,row.Revision,config,row.UpdatedAtUtc);
            }
            if(game.ModeTag==GameModeTags.Quest)
            {
                var quest=JsonSerializer.Deserialize<QuestConfiguration>(game.ModeJson??"null",JsonOptions)
                    ??throw new ApiConflictException("Configuration Quest absente.");
                stages=quest.Objective.Stages.Select(s=>new BoardGameplayQuestStage(s.Id,
                    s.Kind==QuestStageKind.Collect?"collect":"unlock",s.Label)).ToList();
            }
        }
        catch(JsonException){throw new ApiConflictException("Configuration enregistrée illisible.");}
        catch(ApiValidationException){throw new ApiConflictException("Configuration enregistrée invalide.");}
        idBoard??=saved?.IdBoard;
        BoardGameplayBoard? board=null;
        IReadOnlyList<BoardGameplayCell> cells=[];
        if(idBoard.HasValue)
        {
            board=await db.QuerySingleOrDefaultAsync<BoardGameplayBoard>(Cmd(
                "SELECT Id,Name,Revision FROM BoardLayouts WHERE Id=@idBoard",new{idBoard},tx,ct))
                ??throw new KeyNotFoundException("Plateau introuvable.");
            cells=(await db.QueryAsync<BoardGameplayCell>(Cmd("""
                SELECT CellId,Label,Role,SurfaceId FROM BoardLayoutCells
                WHERE IdBoard=@idBoard ORDER BY Label COLLATE NOCASE,CellId
                """,new{idBoard},tx,ct))).ToList();
        }
        bool stale=saved is not null&&(saved.IdBoard!=board?.Id||saved.BoardRevision!=board?.Revision||saved.GameRevision!=game.DraftRevision);
        var result=new BoardGameplayEditor(game.Model(),board,cells,stages,saved,stale,[]);
        var cfg=saved?.Configuration??new();
        var refs=await ReferencesAsync(db,tx,idGame,cfg,ct);
        var issues=BoardGameplayRules.Issues(result,cfg,refs.challenges,refs.categories,includeCells:false);
        var catalog=await BoardMechanicRepository.LoadAsync(db,tx,ct);
        var entries=await EntriesAsync(db,tx,cfg,ct);
        var cellIssues=BoardGameplayRules.CellIssues(result,cfg,refs.challenges,refs.categories,entries);
        issues.AddRange(cellIssues.Select(x=>x.Message));
        issues.AddRange(BoardMechanicRules.ReferenceIssues(cfg,game.ModeTag,catalog,result,cellIssues));
        var choices=catalog.Where(x=>(x.IsSelectable||BoardMechanicRules.AcceptsBank(x))&&x.Configuration.ModeTags.Contains(game.ModeTag)&&x.Kind!="Object")
            .Select(x=>new BoardGameplayMechanicChoice(x.Code,x.Name,x.Kind,x.Revision,
                x.Kind!="Event"||x.Configuration.Trigger!.Sources.Contains("Cell"),
                x.Kind=="Event"&&x.Configuration.Trigger!.Sources.Any(s=>s!="Cell")){
                    AcceptsBank=BoardMechanicRules.AcceptsBank(x),
                    RequiresBank=!x.IsSelectable,
                    MinimumBankSize=BoardMechanicRules.AcceptsBank(x)?BoardMechanicRules.MinimumBankSize(x):0
                }).ToList();
        issues.AddRange(BankEventIssues(cfg,entries,refs.challenges,catalog));
        result=result with{Mechanics=choices,BankEntries=entries,CellIssues=cellIssues};
        if(stale)issues.Insert(0,"Référence au jeu ou au plateau modifiée : vérifier les affectations et confirmer la réassociation.");
        if(game.IsArchived)issues.Insert(0,"Jeu archivé : lecture seule.");
        return result with {Issues=issues};
    }
    public async Task<BoardGameplayEditor?> GetAsync(long idGame,long? idBoard,CancellationToken ct)
    {
        await using var db=await factory.OpenReadOnlyAsync(ct);using var tx=db.BeginTransaction(deferred:true);
        var result=await LoadAsync(db,tx,idGame,idBoard,ct);tx.Commit();return result;
    }
    public async Task<BoardGameplayEditor> SaveAsync(long idGame,SaveBoardGameplayRequest request,AuditActor actor,CancellationToken ct)
    {
        BoardGameplayRules.ValidateRequest(request);
        await using var db=await factory.OpenAsync(ct);using var tx=db.BeginTransaction(deferred:false);
        var editor=await LoadAsync(db,tx,idGame,request.IdBoard,ct)??throw new KeyNotFoundException("Jeu introuvable.");
        if(editor.Game.IsArchived)throw new ApiConflictException("Jeu archivé.");
        if(editor.Board?.Revision!=request.ExpectedBoardRevision||editor.Game.DraftRevision!=request.ExpectedGameRevision||
            (editor.Saved?.Revision??0)!=request.ExpectedRevision)
            throw new ApiConflictException("Révision obsolète. Recharger le jeu et le plateau.");
        if(editor.NeedsRebase&&!request.ConfirmRebase)
            throw new ApiConflictException("Réassociation explicite obligatoire.");
        var refs=await ReferencesAsync(db,tx,idGame,request.Configuration,ct);
        var errors=BoardGameplayRules.Issues(editor,request.Configuration,refs.challenges,refs.categories,structuralOnly:true);
        var catalog=await BoardMechanicRepository.LoadAsync(db,tx,ct);
        errors.AddRange(BoardMechanicRules.ReferenceIssues(request.Configuration,editor.Game.ModeTag,catalog));
        if(request.Configuration.EventBankReferences is {Count:>0})
            errors.AddRange(BankEventIssues(request.Configuration,await EntriesAsync(db,tx,request.Configuration,ct),refs.challenges,catalog));
        if(errors.Count>0)throw new ApiValidationException(string.Join(" ",errors.Take(8)));
        long next=request.ExpectedRevision+1;
        string json=JsonSerializer.Serialize(request.Configuration,JsonOptions);
        string now=DateTimeOffset.UtcNow.ToString("O");
        var args=new{idGame,request.IdBoard,BoardRevision=request.ExpectedBoardRevision,GameRevision=request.ExpectedGameRevision,
            next,json,now,request.ExpectedRevision};
        int changed;
        if(request.ExpectedRevision==0)
            changed=await db.ExecuteAsync(Cmd("""
                INSERT INTO BoardGameplayDrafts(IdGame,IdBoard,BoardRevision,GameRevision,Revision,SchemaVersion,ConfigurationJson,UpdatedAtUtc)
                VALUES(@idGame,@IdBoard,@BoardRevision,@GameRevision,@next,1,@json,@now)
                """,args,tx,ct));
        else
            changed=await db.ExecuteAsync(Cmd("""
                UPDATE BoardGameplayDrafts SET IdBoard=@IdBoard,BoardRevision=@BoardRevision,GameRevision=@GameRevision,
                    Revision=@next,ConfigurationJson=@json,UpdatedAtUtc=@now WHERE IdGame=@idGame AND Revision=@ExpectedRevision
                """,args,tx,ct));
        if(changed!=1)throw new ApiConflictException("Révision fonctionnelle obsolète.");
        // Preserve independent rules on ordinary cell edits. A changed bank used
        // by duels, or a genuine rebase, still demands an explicit rule review.
        int rulesAdvanced=0;
        var oldBank=editor.Saved?.Configuration.QuestionBank;
        var newBank=request.Configuration.QuestionBank;
        bool sameBank=(oldBank is null)==(newBank is null)
            && (oldBank?.ChallengeIds??[]).SequenceEqual(newBank?.ChallengeIds??[])
            && oldBank?.WhenExhausted==newBank?.WhenExhausted;
        if(editor.Saved is not null && !editor.NeedsRebase
            && await db.ExecuteScalarAsync<long>(Cmd("SELECT count(*) FROM sqlite_master WHERE type='table' AND name='BoardRuleDrafts'",null,tx,ct))==1)
            rulesAdvanced=await db.ExecuteAsync(Cmd("""
                UPDATE BoardRuleDrafts SET GameplayRevision=@next,Revision=Revision+1,UpdatedAtUtc=@now
                WHERE IdGame=@idGame AND GameRevision=@GameRevision AND IdBoard=@IdBoard
                  AND BoardRevision=@BoardRevision AND GameplayRevision=@ExpectedRevision
                  AND (@sameBank=1 OR COALESCE(json_extract(ConfigurationJson,'$.duels.source'),'Specific')<>'Bank')
                """,new{idGame,request.IdBoard,BoardRevision=request.ExpectedBoardRevision,
                    GameRevision=request.ExpectedGameRevision,request.ExpectedRevision,next,now,sameBank},tx,ct));
        await AuditSqlWriter.WriteAsync(db,tx,actor,"Game",idGame,"Update",ct,
            JsonSerializer.Serialize(new{operation="BoardGameplay",oldRevision=request.ExpectedRevision,newRevision=next,
                request.IdBoard,boardRevision=request.ExpectedBoardRevision,gameRevision=request.ExpectedGameRevision,
                rulesAdvanced,caseCount=request.Configuration.Cells.Count,questBindingCount=request.Configuration.QuestBindings.Count,bankCount=request.Configuration.QuestionBank?.ChallengeIds.Count??0}));
        var result=(await LoadAsync(db,tx,idGame,request.IdBoard,ct))!;
        tx.Commit();return result;
    }
    public async Task<BoardGameplayChoices> ChoicesAsync(long idGame,string? search,int page,CancellationToken ct)
    {
        await using var db=await factory.OpenReadOnlyAsync(ct);using var tx=db.BeginTransaction(deferred:true);
        var game=await GameAsync(db,tx,idGame,ct)??throw new KeyNotFoundException("Jeu introuvable.");
        if(!BoardGameplayRules.IsBoardMode(game.ModeTag))throw new ApiValidationException("Mode incompatible.");
        const int size=50;
        const string query="""
            FROM Challenges c LEFT JOIN Challenges b ON b.Id=c.BaseChallengeId JOIN ChallengeModes cm ON cm.IdChallenge=c.Id
            WHERE cm.IdGameMode=@mode AND c.IsArchived=0
            AND (@search IS NULL OR instr(lower(c.Name),lower(@search))>0 OR CAST(c.Id AS TEXT)=@search)
            """;
        var args=new{mode=game.IdGameMode,search,offset=((long)page-1)*size,size};
        long total=await db.ExecuteScalarAsync<long>(Cmd("SELECT count(*) "+query,args,tx,ct));
        var entries=(await db.QueryAsync<BoardBankEntry>(Cmd(
            "SELECT c.Id,c.Name,c.TypeCode,COALESCE(c.IdQuestionAnswer,b.IdQuestionAnswer) AS IdQuestionAnswer,"+
            "COALESCE(c.IdQCMQuestion,b.IdQCMQuestion) AS IdQCMQuestion "+
            query+
            " ORDER BY c.Name COLLATE NOCASE,c.Id LIMIT @size OFFSET @offset",args,tx,ct))).ToList();
        tx.Commit();return new(entries.Select(x=>new BoardGameplayChoice(x.Id,x.Name)).ToList(),total,page,size){Entries=entries};
    }
    public async Task<IReadOnlyList<BoardGameplayChoice>> CategoriesAsync(CancellationToken ct)
    {
        await using var db=await factory.OpenReadOnlyAsync(ct);
        return (await db.QueryAsync<BoardGameplayChoice>(new CommandDefinition("SELECT Id,Name FROM Categories ORDER BY Name COLLATE NOCASE,Id",cancellationToken:ct))).ToList();
    }
}
