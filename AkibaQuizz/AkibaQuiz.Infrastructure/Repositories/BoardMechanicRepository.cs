using System.Data;
using System.Text.Json;
using System.Text.Json.Serialization;
using AkibaQuiz.Application.Auditing;
using AkibaQuiz.Application.Interfaces;
using AkibaQuiz.Application.Validation;
using AkibaQuiz.Contracts;
using AkibaQuiz.Contracts.Models.Boards;
using AkibaQuiz.Infrastructure.Database;
using Dapper;
using Microsoft.Data.Sqlite;

namespace AkibaQuiz.Infrastructure.Repositories;

public sealed class BoardMechanicRepository(SqliteConnectionFactory factory):IBoardMechanicRepository
{
    private static readonly JsonSerializerOptions JsonOptions=new(JsonSerializerDefaults.Web)
        {UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow};
    private sealed class Row
    {
        public string Code{get;set;}="";public string Kind{get;set;}="";public string Type{get;set;}="";
        public string Name{get;set;}="";public string Description{get;set;}="";public long Revision{get;set;}
        public bool IsArchived{get;set;}public string ConfigurationJson{get;set;}="";public string UpdatedAtUtc{get;set;}="";
    }
    private sealed class ChallengeModeRow
    {public long Id{get;set;}public string Tag{get;set;}="";}
    private static CommandDefinition Cmd(string sql,object? p,IDbTransaction tx,CancellationToken ct)
        =>new(sql,p,tx,cancellationToken:ct);
    private static SaveBoardMechanicRequest Request(Row row)
    {
        try
        {
            var cfg=JsonSerializer.Deserialize<MechanicConfiguration>(row.ConfigurationJson,JsonOptions)
                ??throw new ApiConflictException("Configuration de mécanique absente.");
            var r=new SaveBoardMechanicRequest{ExpectedRevision=row.Revision,Kind=row.Kind,Type=row.Type,Name=row.Name,
                Description=row.Description,IsArchived=row.IsArchived,Configuration=cfg};
            BoardMechanicRules.Validate(row.Code,r);return r;
        }
        catch(JsonException){throw new ApiConflictException($"Mécanique {row.Code} illisible.");}
        catch(ApiValidationException){throw new ApiConflictException($"Mécanique {row.Code} invalide en base.");}
    }
    private static async Task<(ILookup<long,string> challengeModes,HashSet<long> categories)> LookupAsync(SqliteConnection db,
        IDbTransaction tx,IEnumerable<MechanicConfiguration> configs,CancellationToken ct)
    {
        var list=configs.ToList();
        var ids=JsonSerializer.Serialize(list.SelectMany(c=>c.ChallengeIds).Distinct());
        var cats=JsonSerializer.Serialize(list.SelectMany(c=>c.CategoryIds).Distinct());
        var rows=await db.QueryAsync<ChallengeModeRow>(Cmd("""
            SELECT c.Id,m.Tag FROM Challenges c JOIN ChallengeModes cm ON cm.IdChallenge=c.Id
            JOIN GameModes m ON m.Id=cm.IdGameMode
            WHERE c.IsArchived=0 AND c.Id IN(SELECT value FROM json_each(@ids))
            """,new{ids},tx,ct));
        var categories=await db.QueryAsync<long>(Cmd("""
            SELECT Id FROM Categories WHERE Id IN(SELECT value FROM json_each(@cats))
            """,new{cats},tx,ct));
        return(rows.ToLookup(r=>r.Id,r=>r.Tag),categories.ToHashSet());
    }
    private static List<string> InvalidReferences(MechanicConfiguration cfg,ILookup<long,string> modes,HashSet<long> cats)
    {
        var errors=new List<string>();
        foreach(var id in cfg.ChallengeIds)
            if(!cfg.ModeTags.All(tag=>modes[id].Contains(tag)))errors.Add($"Épreuve #{id} absente, archivée ou incompatible avec les modes choisis.");
        foreach(var id in cfg.CategoryIds)if(!cats.Contains(id))errors.Add($"Catégorie #{id} absente.");
        return errors;
    }
    // Same transaction as F6 load/save: no stale reference validation outside the write transaction.
    internal static async Task<IReadOnlyList<BoardMechanicDefinition>> LoadAsync(SqliteConnection db,IDbTransaction tx,CancellationToken ct)
    {
        var rows=(await db.QueryAsync<Row>(Cmd("""
            SELECT Code,Kind,Type,Name,Description,Revision,IsArchived,ConfigurationJson,UpdatedAtUtc
            FROM BoardMechanics ORDER BY Kind,Name COLLATE NOCASE,Code
            """,null,tx,ct))).ToList();
        if(rows.Count>BoardMechanicRules.MaxDefinitions)throw new ApiConflictException("Catalogue de mécaniques trop volumineux.");
        var parsed=rows.Select(x=>(row:x,request:Request(x))).ToList();
        var lookup=await LookupAsync(db,tx,parsed.Select(x=>x.request.Configuration),ct);
        return parsed.Select(x=>{
            var r=x.request;var spec=BoardMechanicRules.Types.Single(s=>s.Kind==r.Kind&&s.Type==r.Type);
            var issues=BoardMechanicRules.Incomplete(spec,r.Configuration);
            issues.AddRange(InvalidReferences(r.Configuration,lookup.challengeModes,lookup.categories));
            return new BoardMechanicDefinition(x.row.Code,r.Kind,r.Type,r.Name,r.Description,x.row.Revision,r.IsArchived,
                r.Configuration,x.row.UpdatedAtUtc,issues);
        }).ToList();
    }
    public async Task<IReadOnlyList<BoardMechanicDefinition>> ListAsync(CancellationToken ct)
    {
        await using var db=await factory.OpenReadOnlyAsync(ct);using var tx=db.BeginTransaction(deferred:true);
        var items=await LoadAsync(db,tx,ct);tx.Commit();return items;
    }
    public async Task<BoardMechanicDefinition?> GetAsync(string code,CancellationToken ct)
        =>(await ListAsync(ct)).SingleOrDefault(x=>x.Code==code);
    public async Task<IReadOnlyList<BoardMechanicRevision>> HistoryAsync(string code,CancellationToken ct)
    {
        await using var db=await factory.OpenReadOnlyAsync(ct);using var tx=db.BeginTransaction(deferred:true);
        var rows=await db.QueryAsync<BoardMechanicRevision>(Cmd("""
            SELECT Code,Revision,AtUtc,ActorType,ActorId,SnapshotJson FROM BoardMechanicRevisions
            WHERE Code=@code ORDER BY Revision DESC LIMIT 100
            """,new{code},tx,ct));
        tx.Commit();return rows.ToList();
    }
    public async Task<BoardMechanicDefinition> SaveAsync(string code,SaveBoardMechanicRequest request,AuditActor actor,CancellationToken ct)
    {
        BoardMechanicRules.Validate(code,request);
        await using var db=await factory.OpenAsync(ct);using var tx=db.BeginTransaction(deferred:false);
        var rows=await LoadAsync(db,tx,ct);
        var old=rows.SingleOrDefault(x=>x.Code==code);
        if((old?.Revision??0)!=request.ExpectedRevision)throw new ApiConflictException("Révision obsolète. Recharger la mécanique.");
        if(old is not null&&(old.Kind!=request.Kind||old.Type!=request.Type))throw new ApiValidationException("Famille et type immuables.");
        if(old is null&&rows.Count>=BoardMechanicRules.MaxDefinitions)throw new ApiConflictException("500 mécaniques maximum.");
        var refs=await LookupAsync(db,tx,new[]{request.Configuration},ct);
        var errors=InvalidReferences(request.Configuration,refs.challengeModes,refs.categories);
        // Archiving must remain possible if a referenced question was already archived.
        if(!request.IsArchived&&errors.Count>0)throw new ApiValidationException(string.Join(" ",errors.Take(8)));
        long next=request.ExpectedRevision+1;string now=DateTimeOffset.UtcNow.ToString("O");
        string json=JsonSerializer.Serialize(request.Configuration,JsonOptions);
        var p=new{code,request.Kind,request.Type,request.Name,request.Description,request.IsArchived,next,now,json,request.ExpectedRevision};
        int changed;
        if(old is null)changed=await db.ExecuteAsync(Cmd("""
            INSERT INTO BoardMechanics(Code,Kind,Type,Name,Description,Revision,IsArchived,SchemaVersion,ConfigurationJson,UpdatedAtUtc)
            VALUES(@code,@Kind,@Type,@Name,@Description,@next,@IsArchived,1,@json,@now)
            """,p,tx,ct));
        else changed=await db.ExecuteAsync(Cmd("""
            UPDATE BoardMechanics SET Name=@Name,Description=@Description,Revision=@next,IsArchived=@IsArchived,
            ConfigurationJson=@json,UpdatedAtUtc=@now WHERE Code=@code AND Revision=@ExpectedRevision
            """,p,tx,ct));
        if(changed!=1)throw new ApiConflictException("Révision de mécanique obsolète.");
        var result=(await LoadAsync(db,tx,ct)).Single(x=>x.Code==code);
        string snapshot=JsonSerializer.Serialize(result,JsonOptions);
        await db.ExecuteAsync(Cmd("""
            INSERT INTO BoardMechanicRevisions(Code,Revision,AtUtc,ActorType,ActorId,SnapshotJson)
            VALUES(@code,@next,@now,@ActorType,@ActorId,@snapshot)
            """,new{code,next,now,actor.ActorType,actor.ActorId,snapshot},tx,ct));
        tx.Commit();return result;
    }
}
