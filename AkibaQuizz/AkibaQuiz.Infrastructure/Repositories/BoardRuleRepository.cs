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

public sealed class BoardRuleRepository(SqliteConnectionFactory factory):IBoardRuleRepository
{
    private static readonly JsonSerializerOptions Options=new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,
        Converters={new JsonStringEnumConverter(JsonNamingPolicy.CamelCase,allowIntegerValues:false)}
    };
    private sealed class TimingRow
    {public string CommonJson{get;set;}="";public string? ModeJson{get;set;}}
    private sealed class Row
    {
        public long IdGame{get;set;}public long GameRevision{get;set;}public long IdBoard{get;set;}
        public long BoardRevision{get;set;}public long GameplayRevision{get;set;}public long Revision{get;set;}
        public int SchemaVersion{get;set;}public string ConfigurationJson{get;set;}="";public string UpdatedAtUtc{get;set;}="";
        public BoardRuleDraft ToDraft(BoardRuleConfiguration c)=>new(IdGame,GameRevision,IdBoard,BoardRevision,GameplayRevision,Revision,SchemaVersion,c,UpdatedAtUtc);
    }
    private static CommandDefinition Cmd(string sql,object? args,IDbTransaction tx,CancellationToken ct)
        =>new(sql,args,tx,cancellationToken:ct);

    private static async Task<IReadOnlyList<BoardGameplayChoice>> ReferencesAsync(SqliteConnection db,IDbTransaction tx,
        long idGame,BoardRuleConfiguration c,CancellationToken ct)
    {
        var ids=JsonSerializer.Serialize(c.Duels.ChallengeIds.Concat(c.Economy.ChallengeRewards.Select(x=>x.ChallengeId)).Distinct());
        var rows=await db.QueryAsync<BoardGameplayChoice>(Cmd("""
            SELECT c.Id,c.Name FROM Challenges c JOIN ChallengeModes cm ON cm.IdChallenge=c.Id
            JOIN Games g ON g.Id=@idGame AND g.IdGameMode=cm.IdGameMode
            WHERE c.IsArchived=0 AND c.Id IN(SELECT value FROM json_each(@ids))
            ORDER BY c.Name COLLATE NOCASE,c.Id
            """,new{idGame,ids},tx,ct));
        return rows.ToList();
    }

    internal static async Task<BoardRuleEditor?> LoadAsync(SqliteConnection db,IDbTransaction tx,long idGame,CancellationToken ct)
    {
        // Use the F6-compatible snapshot in the same transaction. No stale state from a separate connection.
        var gameplay=await BoardGameplayRepository.LoadAsync(db,tx,idGame,null,ct);
        if(gameplay is null)return null;
        var timing=await db.QuerySingleOrDefaultAsync<TimingRow>(Cmd(
            "SELECT CommonJson,ModeJson FROM GameDraftConfigurations WHERE IdGame=@idGame",new{idGame},tx,ct))
            ??throw new ApiConflictException("Configuration de jeu absente.");
        var row=await db.QuerySingleOrDefaultAsync<Row>(Cmd("SELECT * FROM BoardRuleDrafts WHERE IdGame=@idGame",new{idGame},tx,ct));
        BoardRuleDraft? saved=null;
        CommonGameConfiguration common;
        int? turnLimit;
        try
        {
            common=JsonSerializer.Deserialize<CommonGameConfiguration>(timing.CommonJson,Options)
                ??throw new ApiConflictException("Configuration commune absente.");
            turnLimit=gameplay.Game.ModeTag==GameModeTags.Rush
                ?(JsonSerializer.Deserialize<RushConfiguration>(timing.ModeJson??"null",Options)
                    ??throw new ApiConflictException("Configuration Rush absente.")).Board?.TurnTimeLimitSeconds
                :(JsonSerializer.Deserialize<QuestConfiguration>(timing.ModeJson??"null",Options)
                    ??throw new ApiConflictException("Configuration Quest absente.")).Board?.TurnTimeLimitSeconds;
            if(row is not null)
            {
                if(row.SchemaVersion!=1)throw new ApiConflictException("Version de règles inconnue.");
                var c=JsonSerializer.Deserialize<BoardRuleConfiguration>(row.ConfigurationJson,Options);
                BoardRuleValidator.Validate(c);
                saved=row.ToDraft(c!);
            }
        }
        catch(JsonException){throw new ApiConflictException("Configuration des règles ou du jeu illisible.");}
        catch(ApiValidationException){throw new ApiConflictException("Configuration enregistrée des règles invalide.");}

        var config=saved?.Configuration??BoardRuleValidator.Default(gameplay.Game.ModeTag);
        var objects=await BoardMechanicRepository.LoadAsync(db,tx,ct);
        var choices=objects.Where(x=>x.Kind=="Object"&&x.IsSelectable&&x.Configuration.ModeTags.Contains(gameplay.Game.ModeTag))
            .Select(x=>new BoardRuleObjectChoice(x.Code,x.Name,x.Type,x.Revision)).ToList();
        var challenges=await ReferencesAsync(db,tx,idGame,config,ct);
        bool stale=saved is not null&&(gameplay.NeedsRebase||
            saved.GameRevision!=gameplay.Game.DraftRevision||saved.IdBoard!=gameplay.Board?.Id||
            saved.BoardRevision!=gameplay.Board?.Revision||saved.GameplayRevision!=gameplay.Saved?.Revision);
        bool canSave=!gameplay.Game.IsArchived&&gameplay.Board is not null&&gameplay.Saved is not null&&!gameplay.NeedsRebase;
        var issues=new List<string>();
        if(!canSave)issues.Add("Enregistrer d'abord les cases sur un jeu et un plateau à jour, non archivés.");
        if(saved is null)issues.Add("Règles H non enregistrées : les valeurs affichées sont un brouillon proposé.");
        if(stale)issues.Add("Le jeu, le plateau ou les cases ont changé : réassociation explicite requise.");
        // Cell-specific diagnostics belong to the case inspector and publication report.
        var cellMessages=gameplay.CellIssues.Select(x=>x.Message).ToHashSet();
        issues.AddRange(gameplay.Issues.Where(x=>!cellMessages.Contains(x)).Select(x=>"Cases : "+x));
        try{BoardRuleValidator.ValidateModeAndTime(config,gameplay.Game.ModeTag,turnLimit,common.MaximumPlayers);}
        catch(ApiValidationException ex){issues.Add(ex.Message);}
        issues.AddRange(BoardRuleValidator.ReferenceIssues(config,gameplay.Game.ModeTag,objects,challenges.Select(x=>x.Id).ToHashSet()));
        issues.AddRange(BoardRuleValidator.Incomplete(config,common.SessionTimeLimitSeconds,turnLimit,common.MaximumPlayers));
        int bankCount=gameplay.Saved?.Configuration.QuestionBank?.ChallengeIds.Count??0;
        bool bankAvailable=bankCount>0&&!gameplay.Issues.Any(x=>x.StartsWith("Banque :",StringComparison.Ordinal));
        if(config.Duels.Source=="Bank"&&!bankAvailable)issues.Add("Duels : enregistrer une banque de jeu non vide et valide.");
        return new(gameplay.Game,gameplay.Board,gameplay.Saved?.Revision,common.MinimumPlayers,common.MaximumPlayers,
            common.SessionTimeLimitSeconds,turnLimit,saved,config,BoardRuleValidator.Policy(gameplay.Game.ModeTag),
            choices,challenges,stale,canSave,issues.Distinct().ToList()){GameBankCount=bankCount,GameBankAvailable=bankAvailable};
    }

    public async Task<BoardRuleEditor?> GetAsync(long idGame,CancellationToken ct)
    {
        await using var db=await factory.OpenReadOnlyAsync(ct);using var tx=db.BeginTransaction(deferred:true);
        var editor=await LoadAsync(db,tx,idGame,ct);tx.Commit();return editor;
    }

    public async Task<BoardRuleEditor> SaveAsync(long idGame,SaveBoardRulesRequest request,AuditActor actor,CancellationToken ct)
    {
        BoardRuleValidator.ValidateId(idGame);BoardRuleValidator.ValidateRequest(request);
        await using var db=await factory.OpenAsync(ct);using var tx=db.BeginTransaction(deferred:false);
        var current=await LoadAsync(db,tx,idGame,ct)??throw new KeyNotFoundException("Jeu introuvable.");
        if(!current.CanSave)throw new ApiConflictException("Jeu archivé ou configuration de cases absente/obsolète.");
        if(current.Game.DraftRevision!=request.ExpectedGameRevision||current.Board?.Id!=request.ExpectedBoardId||
            current.Board?.Revision!=request.ExpectedBoardRevision||current.GameplayRevision!=request.ExpectedGameplayRevision||
            (current.Saved?.Revision??0)!=request.ExpectedRevision)
            throw new ApiConflictException("Révision obsolète. Recharger les règles.");
        if(current.NeedsRebase&&!request.ConfirmRebase)throw new ApiConflictException("Réassociation explicite obligatoire.");
        BoardRuleValidator.ValidateModeAndTime(request.Configuration,current.Game.ModeTag,current.TurnTimeLimitSeconds,current.MaximumPlayers);
        if(request.Configuration.Duels.Source=="Bank"&&!current.GameBankAvailable)
            throw new ApiValidationException("Duels : enregistrer une banque de jeu non vide et valide.");
        var mechanics=await BoardMechanicRepository.LoadAsync(db,tx,ct);
        var refs=await ReferencesAsync(db,tx,idGame,request.Configuration,ct);
        var errors=BoardRuleValidator.ReferenceIssues(request.Configuration,current.Game.ModeTag,mechanics,refs.Select(x=>x.Id).ToHashSet());
        if(errors.Count>0)throw new ApiValidationException(string.Join(" ",errors.Take(8)));
        long next=request.ExpectedRevision+1;
        string json=JsonSerializer.Serialize(request.Configuration,Options),now=DateTimeOffset.UtcNow.ToString("O");
        var p=new{idGame,GameRevision=request.ExpectedGameRevision,IdBoard=request.ExpectedBoardId,
            BoardRevision=request.ExpectedBoardRevision,GameplayRevision=request.ExpectedGameplayRevision,
            next,json,now,request.ExpectedRevision};
        int changed;
        if(request.ExpectedRevision==0)
            changed=await db.ExecuteAsync(Cmd("""
                INSERT INTO BoardRuleDrafts(IdGame,GameRevision,IdBoard,BoardRevision,GameplayRevision,Revision,SchemaVersion,ConfigurationJson,UpdatedAtUtc)
                VALUES(@idGame,@GameRevision,@IdBoard,@BoardRevision,@GameplayRevision,@next,1,@json,@now)
                """,p,tx,ct));
        else changed=await db.ExecuteAsync(Cmd("""
                UPDATE BoardRuleDrafts SET GameRevision=@GameRevision,IdBoard=@IdBoard,BoardRevision=@BoardRevision,
                    GameplayRevision=@GameplayRevision,Revision=@next,ConfigurationJson=@json,UpdatedAtUtc=@now
                WHERE IdGame=@idGame AND Revision=@ExpectedRevision
                """,p,tx,ct));
        if(changed!=1)throw new ApiConflictException("Révision des règles obsolète.");
        await AuditSqlWriter.WriteAsync(db,tx,actor,"Game",idGame,"Update",ct,
            JsonSerializer.Serialize(new{operation="BoardRules",oldRevision=request.ExpectedRevision,newRevision=next,
                gameRevision=request.ExpectedGameRevision,boardId=request.ExpectedBoardId,
                boardRevision=request.ExpectedBoardRevision,gameplayRevision=request.ExpectedGameplayRevision,
                objectCount=request.Configuration.Inventory.ObjectPool.Count,duelCount=request.Configuration.Duels.ChallengeIds.Count,
                rewardCount=request.Configuration.Economy.ChallengeRewards.Count}));
        var result=(await LoadAsync(db,tx,idGame,ct))!;
        tx.Commit();return result;
    }
}
