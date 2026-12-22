using System.Data;
using System.Text.Json;
using AkibaQuiz.Application.Interfaces;
using AkibaQuiz.Application.Auditing;
using AkibaQuiz.Application.Validation;
using AkibaQuiz.Contracts;
using AkibaQuiz.Contracts.Models;
using AkibaQuiz.Contracts.Models.Challenges;
using AkibaQuiz.Contracts.Requests;
using AkibaQuiz.Infrastructure.Auditing;
using AkibaQuiz.Infrastructure.Database;
using Dapper;
using Microsoft.Data.Sqlite;

namespace AkibaQuiz.Infrastructure.Repositories;

// The batch creates catalogue entries, not a game draft. The user then saves
// their bank using the normal revision-guarded BoardGameplay transaction.
public sealed class QuickChallengeRepository(SqliteConnectionFactory factory,IAuditActorProvider actorProvider):IQuickChallengeService
{
    private sealed class GameRow
    {
        public long IdGameMode{get;set;}
        public string ModeTag{get;set;}="";
        public bool IsArchived{get;set;}
    }
    private sealed class ExistingRow
    {
        public long Id{get;set;} public string Name{get;set;}=""; public string TypeCode{get;set;}="";
        public long? IdQuestionAnswer{get;set;} public long? IdQCMQuestion{get;set;}
    }
    private static CommandDefinition Cmd(string sql,object? args,IDbTransaction tx,CancellationToken ct)
        =>new(sql,args,tx,cancellationToken:ct);

    public async Task<IReadOnlyList<QuickChallengeResult>> CreateForGameAsync(long idGame,QuickChallengeRequest request,CancellationToken ct)
    {
        var items=request?.Questions;
        if(idGame<=0||items is null||items.Count is <1 or >100||
            items.Any(x=>x is null||x.Id<=0||x.Kind is not ("QuestionAnswer" or "QCM"))||
            items.Distinct().Count()!=items.Count)
            throw new ApiValidationException("Sélectionner de 1 à 100 questions sources distinctes.");
        var actor=actorProvider.GetCurrent();
        if(string.IsNullOrWhiteSpace(actor.ActorId)||actor.ActorId.Length>128)
            throw new InvalidOperationException("Identifiant d'auteur invalide.");
        try
        {
            await using var db=await factory.OpenAsync(ct);
            using var tx=db.BeginTransaction(deferred:false);
            var game=await db.QuerySingleOrDefaultAsync<GameRow>(Cmd("""
                SELECT g.IdGameMode,g.IsArchived,m.Tag AS ModeTag
                FROM Games g JOIN GameModes m ON m.Id=g.IdGameMode WHERE g.Id=@idGame
                """,new{idGame},tx,ct))??throw new KeyNotFoundException("Jeu introuvable.");
            if(game.IsArchived)throw new ApiConflictException("Jeu archivé.");
            if(!BoardGameplayRules.IsBoardMode(game.ModeTag))throw new ApiValidationException("Mode Rush/Quest requis.");
            var result=new List<QuickChallengeResult>();
            foreach(var item in items)
            {
                bool qcm=item.Kind=="QCM";
                long? qaId=qcm?null:item.Id,qcmId=qcm?item.Id:null;
                var type=ChallengeTypeCodes.QuestionAnswer;
                string? question=await db.QuerySingleOrDefaultAsync<string>(Cmd(
                    qcm?"SELECT Question FROM QCMQuestion WHERE Id=@id":"SELECT Question FROM QuestionsAnswers WHERE Id=@id",
                    new{id=item.Id},tx,ct));
                if(string.IsNullOrWhiteSpace(question))throw new ApiValidationException($"Question {item.Kind} #{item.Id} absente ou vide.");
                if(qcm)
                {
                    long correct=await db.ExecuteScalarAsync<long>(Cmd(
                        "SELECT COUNT(*) FROM QCMQuizz WHERE IdQCMQuestion=@id AND upper(IsTrue)='TRUE'",
                        new{id=item.Id},tx,ct));
                    type=correct>1?ChallengeTypeCodes.QcmMultiple:ChallengeTypeCodes.QcmSingle;
                }
                string name=question.Trim();
                if(name.Length>200)name=name[..200].TrimEnd();
                if(name.Length<2)name=$"Question #{item.Id}";
                ChallengeValidator.Validate(null,new SaveChallengeRequest{Name=name,TypeCode=type,
                    ModeTags=[game.ModeTag],IdQuestionAnswer=qaId,IdQCMQuestion=qcmId});
                await ChallengeReferenceGuard.ValidateAsync(db,tx,type,qaId,qcmId,null,false,ct);
                long modeId=game.IdGameMode;
                if(await db.ExecuteScalarAsync<long>(Cmd(
                    "SELECT count(*) FROM ChallengeTypeModes WHERE TypeCode=@type AND IdGameMode=@modeId",
                    new{type,modeId},tx,ct))!=1)
                    throw new ApiValidationException("Type incompatible avec le mode du jeu.");
                var existing=await db.QuerySingleOrDefaultAsync<ExistingRow>(Cmd("""
                    SELECT c.Id,c.Name,c.TypeCode,c.IdQuestionAnswer,c.IdQCMQuestion
                    FROM Challenges c JOIN ChallengeModes cm ON cm.IdChallenge=c.Id
                    WHERE c.IsArchived=0 AND c.TypeCode=@type AND cm.IdGameMode=@modeId
                        AND c.IdQuestionAnswer IS @qaId AND c.IdQCMQuestion IS @qcmId
                    ORDER BY c.Id LIMIT 1
                    """,new{type,modeId,qaId,qcmId},tx,ct));
                if(existing is not null){result.Add(new(existing.Id,existing.Name,existing.TypeCode,existing.IdQuestionAnswer,existing.IdQCMQuestion,false));continue;}
                var now=DateTimeOffset.UtcNow.ToString("O");
                long key=await db.ExecuteScalarAsync<long>(Cmd("""
                    INSERT INTO Challenges(Name,TypeCode,IsArchived,IdQuestionAnswer,IdQCMQuestion,IdMedia,
                        BaseChallengeId,ConfigurationJson,Author,CreatedAtUtc,UpdatedAtUtc)
                    VALUES(@name,@type,0,@qaId,@qcmId,NULL,NULL,'{}',@author,@now,@now) RETURNING Id
                    """,new{name,type,qaId,qcmId,author=actor.ActorId,now},tx,ct));
                await db.ExecuteAsync(Cmd("INSERT INTO ChallengeModes(IdChallenge,TypeCode,IdGameMode) VALUES(@key,@type,@modeId)",
                    new{key,type,modeId},tx,ct));
                await AuditSqlWriter.WriteAsync(db,tx,actor,"Challenge",key,"Create",ct,
                    JsonSerializer.Serialize(new{operation="QuickChallenge",idGame,item.Kind,sourceId=item.Id,mode=game.ModeTag}));
                result.Add(new(key,name,type,qaId,qcmId,true));
            }
            tx.Commit();
            return result;
        }
        catch(SqliteException ex) when(ex.SqliteErrorCode==19)
        {throw new ApiConflictException("Contrainte SQLite : aucune création du lot enregistrée.");}
    }
}
