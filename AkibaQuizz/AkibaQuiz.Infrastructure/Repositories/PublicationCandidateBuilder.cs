using System.Data;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using AkibaQuiz.Application.Interfaces.Media;
using AkibaQuiz.Application.Services.Media;
using AkibaQuiz.Application.Validation;
using AkibaQuiz.Contracts;
using AkibaQuiz.Contracts.Models;
using AkibaQuiz.Contracts.Models.Boards;
using AkibaQuiz.Contracts.Models.Challenges;
using AkibaQuiz.Contracts.Models.Games;
using AkibaQuiz.Contracts.Models.Publications;
using AkibaQuiz.Contracts.Models.Stages;
using AkibaQuiz.Contracts.Requests;
using Dapper;
using Microsoft.Data.Sqlite;

namespace AkibaQuiz.Infrastructure.Repositories;

// The candidate is compiled exclusively from the caller's SQLite transaction.
// No live media URL, external DB lookup or mutable draft references at download time.
internal sealed class PublicationCandidateBuilder(SqliteConnection db,IDbTransaction tx,IMediaStorageProvider media,CancellationToken ct,bool retainBytes)
{
    internal const int MaxAssetBytes=64*1024*1024;
    internal const long MaxTotalAssetBytes=256L*1024*1024;
    internal const int MaxJsonBytes=32*1024*1024;
    internal const int MaxAssets=2000;
    internal static readonly JsonSerializerOptions Options=new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,
        Converters={new JsonStringEnumConverter(JsonNamingPolicy.CamelCase,allowIntegerValues:false)}
    };
    internal static string Hash(byte[] bytes)=>Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    internal sealed record Candidate(GamePublicationReport Report,string? Json,IReadOnlyDictionary<string,byte[]> Blobs,
        IReadOnlyList<PublicationAsset> Assets);
    private sealed class DefinitionRow
    {
        public long Id{get;set;}public string Name{get;set;}="";public string ModeTag{get;set;}="";
        public long DraftRevision{get;set;}public bool IsArchived{get;set;}
    }
    private sealed class ChallengeRow
    {
        public long Id{get;set;} public string Name{get;set;}="";public string TypeCode{get;set;}="";
        public long Revision{get;set;}public bool IsArchived{get;set;}public int SchemaVersion{get;set;}
        public long? IdQuestionAnswer{get;set;}public long? IdQCMQuestion{get;set;}public long? IdMedia{get;set;}public long? BaseChallengeId{get;set;}
        public string ConfigurationJson{get;set;}="";
    }
    private sealed class Specific
    {
        public Specific(){}
        public EstimationConfiguration? Estimation{get;set;}
        public VideoExtractConfiguration? Video{get;set;}
    }
    private sealed class ModeRow {public long Id{get;set;}public string Tag{get;set;}="";}
    private sealed class QuestionRow
    {
        public long Id{get;set;}public string Question{get;set;}="";public string? Answer{get;set;}public long IdCategory{get;set;}
    }
    private sealed class AnswerRow
    {
        public long IdQuestion{get;set;}public long Id{get;set;}public long IdQCMAnswer{get;set;}
        public string Answer{get;set;}="";public string IsTrue{get;set;}="";
    }
    private sealed class TagRow
    {
        public long IdQuestion{get;set;}public long Id{get;set;}public string Name{get;set;}="";public string? Color{get;set;}
    }
    private sealed class AssociationRow
    {
        public long IdQuestion{get;set;}public long Id{get;set;}public long IdMedia{get;set;}public string TypeDisplay{get;set;}="";
    }
    private sealed class MediaRow
    {
        public long Id{get;set;}public string Filename{get;set;}="";public string MediaType{get;set;}="";
    }
    private sealed class StageRow
    {
        public string StageJson{get;set;}="";public string GeometryJson{get;set;}="";public string ImageSha256{get;set;}="";
        public string SurfaceRevision{get;set;}="";public long IdCapture{get;set;}public byte[] Png{get;set;}=[];
    }
    private readonly List<PublicationIssue> issues=[];
    private readonly List<PublicationAsset> assets=[];
    private readonly Dictionary<string,byte[]> blobs=new(StringComparer.Ordinal);
    private readonly HashSet<long> challengeIds=[],qaIds=[],qcmIds=[],categoryIds=[],mediaIds=[];
    private long assetBytes;
    private bool bad;
    private int omitted;
    private CommandDefinition Cmd(string sql,object? args=null)=>new(sql,args,tx,cancellationToken:ct);
    private static string Ids(IEnumerable<long> ids)=>JsonSerializer.Serialize(ids.Distinct().OrderBy(x=>x));
    private void Issue(string severity,string section,string code,string message)
    {
        if(severity=="Error")bad=true;
        var item=new PublicationIssue(severity,section,code,message);
        if(issues.Contains(item))return;
        if(issues.Count<250)issues.Add(item);else omitted++;
    }
    private void Error(string section,string code,string message)=>Issue("Error",section,code,message);
    private void Warn(string section,string code,string message)=>Issue("Warning",section,code,message);
    private bool Check(Action action,string section,string code)
    {
        try{action();return true;}
        catch(ApiValidationException e){Error(section,code,e.Message);return false;}
        catch(ApiConflictException e){Error(section,code,e.Message);return false;}
        catch(JsonException){Error(section,code,"JSON enregistré invalide.");return false;}
    }
    private static string MediaKey(long id)=>"media-"+id.ToString(System.Globalization.CultureInfo.InvariantCulture);
    private bool AddAsset(string key,long? id,string name,string type,string mime,byte[] bytes,string? expectedHash=null)
    {
        if(assets.Count>=MaxAssets||bytes.Length is <1 or >MaxAssetBytes||assetBytes+bytes.Length>MaxTotalAssetBytes)
        {Error("Médias","ASSET_LIMIT",$"{name} : limite de publication dépassée (64 Mio/fichier, 256 Mio/version, 2000 fichiers).");return false;}
        var sha=Hash(bytes);
        if(expectedHash is not null&&!sha.Equals(expectedHash,StringComparison.OrdinalIgnoreCase))
        {Error("Médias","HASH_MISMATCH",$"{name} : contenu différent de l'empreinte attendue.");return false;}
        assets.Add(new(key,id,name,type,mime,sha,bytes.LongLength));assetBytes+=bytes.Length;
        if(retainBytes)blobs.TryAdd(sha,bytes);
        return true;
    }

    private async Task<PublicationBoard?> BoardAsync(GameDraft game)
    {
        BoardGameplayEditor? gameplay;
        BoardRuleEditor? rules;
        try
        {
            gameplay=await BoardGameplayRepository.LoadAsync(db,tx,game.Game.Id,null,ct);
            rules=await BoardRuleRepository.LoadAsync(db,tx,game.Game.Id,ct);
        }
        catch(ApiValidationException e){Error("Plateau","BOARD_INVALID",e.Message);return null;}
        catch(ApiConflictException e){Error("Plateau","BOARD_INVALID",e.Message);return null;}
        catch(KeyNotFoundException){Error("Plateau","BOARD_MISSING","Plateau de référence introuvable.");return null;}
        if(gameplay is null||rules is null){Error("Plateau","BOARD_MISSING","Configuration de plateau absente.");return null;}
        foreach(var x in gameplay.Issues.Where(x=>x!="Référence au jeu ou au plateau modifiée : vérifier les affectations et confirmer la réassociation."))
            Error("Cases","GAMEPLAY_ISSUE",x);
        foreach(var x in rules.Issues.Where(x=>!x.StartsWith("Cases : ",StringComparison.Ordinal)
            &&x!="Le jeu, le plateau ou les cases ont changé : réassociation explicite requise."
            &&x!="Règles H non enregistrées : les valeurs affichées sont un brouillon proposé."
            &&x!="Enregistrer d'abord les cases sur un jeu et un plateau à jour, non archivés."))
            Error("Règles","RULE_ISSUE",x);
        if(gameplay.Board is null||gameplay.Saved is null)
        {Error("Cases","GAMEPLAY_NOT_SAVED","Enregistrer les cases et le plateau avant la publication.");return null;}
        if(rules.Saved is null)Error("Règles","RULES_NOT_SAVED","Enregistrer les règles du jeu.");
        if(gameplay.NeedsRebase)
            Error("Cases","REBASE_REQUIRED","Vérifier et enregistrer les cases sur les dernières révisions du jeu et du plateau.");
        else if(rules.NeedsRebase||!rules.CanSave)
            Error("Règles","REBASE_REQUIRED","Vérifier et enregistrer les règles sur les dernières révisions des cases et du jeu.");
        var cfg=gameplay.Saved.Configuration;
        var rule=rules.Configuration;
        challengeIds.UnionWith(cfg.Cells.SelectMany(x=>x.ChallengeIds));
        challengeIds.UnionWith(cfg.QuestionBank?.ChallengeIds??[]);
        challengeIds.UnionWith(rule.Duels.ChallengeIds);
        challengeIds.UnionWith(rule.Economy.ChallengeRewards.Select(x=>x.ChallengeId));
        categoryIds.UnionWith(cfg.Cells.Select(x=>x.Effect?.CategoryId).OfType<long>());
        if(!cfg.Cells.Any(x=>x.Kind=="Challenge"))Error("Cases","NO_CHALLENGE_CELL","Le plateau doit proposer au moins une case Épreuve.");
        if(cfg.QuestionBank is null)Warn("Banque","NO_GAME_BANK","Aucune banque de renouvellement : seules les séquences et pools explicites pourront être utilisés.");
        if(!cfg.EnabledEvents.Any()&&!cfg.Cells.Any(x=>x.Kind=="Event"))
            Warn("Événements","NO_EVENTS","Aucun événement dynamique ou sur case configuré.");
        if(rule.RushFinale is {Enabled:true})
            Warn("Règles","RUSH_FINALE","Finale Rush configurée : son exécution devra être qualifiée dans Ciel.");
        var entries=gameplay.BankEntries.ToDictionary(x=>x.Id);
        foreach(var c in cfg.Cells.Where(x=>x.Kind=="Challenge"))
        {
            if(c.MaxActivations is int limit&&limit<c.ChallengeIds.Count)
                Error("Cases","ACTIVATION_LIMIT",$"Case {c.CellId} : limite d'activations inférieure à la séquence.");
            // H2 allows explicit repetitions in drafts. Publication requires two distinct sources.
            var sourceIds=c.ChallengeIds.Where(entries.ContainsKey).Select(id=>entries[id])
                .Select(x=>x.IdQuestionAnswer.HasValue?("QA",x.IdQuestionAnswer.Value):
                    x.IdQCMQuestion.HasValue?("QCM",x.IdQCMQuestion.Value):("CH",x.Id)).Distinct().Count();
            if(sourceIds<2)Error("Cases","DISTINCT_QUESTIONS",$"Case {c.CellId} : au moins deux questions sources distinctes.");
        }
        // Copy exactly the selected mechanics, including their own explicit question pools.
        var codes=cfg.Cells.Select(x=>x.Effect?.Catalog?.Code??x.Effect?.EventCode).OfType<string>()
            .Concat(cfg.EnabledEvents.Select(x=>x.Code)).Concat((cfg.EventBankReferences??[]).Select(x=>x.Code)).Concat(rule.Inventory.ObjectPool.Select(x=>x.Code))
            .Distinct(StringComparer.Ordinal).ToHashSet(StringComparer.Ordinal);
        var all=await BoardMechanicRepository.LoadAsync(db,tx,ct);
        var mechanics=all.Where(x=>codes.Contains(x.Code)).OrderBy(x=>x.Code,StringComparer.Ordinal).ToList();
        if(mechanics.Count!=codes.Count)Error("Mécaniques","MECHANIC_MISSING","Une mécanique référencée est absente.");
        foreach(var m in mechanics)
        {
            challengeIds.UnionWith(m.Configuration.ChallengeIds);
            categoryIds.UnionWith(m.Configuration.CategoryIds);
        }
        var storage=await BoardLayoutRepository.ReadAsync(db,tx,gameplay.Board.Id,ct);
        if(storage is null){Error("Plateau","LAYOUT_MISSING","Plateau physique absent.");return null;}
        if(storage.Board.Revision!=gameplay.Board.Revision)throw new ApiConflictException("Révision de plateau incohérente.");
        var stage=await db.QuerySingleOrDefaultAsync<StageRow>(Cmd("""
            SELECT c.ManifestJson AS StageJson,g.ManifestJson AS GeometryJson,g.IdCapture,g.SurfaceRevision,c.ImageSha256,i.Png
            FROM StageGeometryRevisions g JOIN StageCaptures c ON c.Id=g.IdCapture
            JOIN StageMapImages i ON i.Sha256=c.ImageSha256 WHERE g.Id=@id
            """,new{id=storage.Board.IdGeometry}));
        if(stage is null){Error("Plateau","STAGE_MISSING","Capture ou géométrie SSS absente.");return null;}
        StageManifest manifest;StageGeometryManifest geometry;
        try
        {
            manifest=StagePackageReader.Deserialize(stage.StageJson);
            geometry=StageGeometryReader.Deserialize(stage.GeometryJson);
        }
        catch(JsonException){Error("Plateau","STAGE_JSON","Manifestes SSS illisibles.");return null;}
        catch(ApiValidationException e){Error("Plateau","STAGE_JSON",e.Message);return null;}
        catch(ApiConflictException e){Error("Plateau","STAGE_JSON",e.Message);return null;}
        if(stage.IdCapture!=storage.Board.IdCapture||manifest.StageId!=geometry.StageId||
           manifest.CaptureRevision!=geometry.CaptureRevision||stage.SurfaceRevision!=geometry.SurfaceRevision||
           !stage.ImageSha256.Equals(manifest.Map.ImageSha256,StringComparison.OrdinalIgnoreCase)||
           !stage.ImageSha256.Equals(geometry.ImageSha256,StringComparison.OrdinalIgnoreCase))
        {Error("Plateau","STAGE_REFERENCE","Références de capture et de géométrie incohérentes.");return null;}
        AddAsset("stage-map",null,"stage.png","Image","image/png",stage.Png,stage.ImageSha256);
        var request=new SaveBoardLayoutRequest{ExpectedRevision=storage.Board.Revision,Name=storage.Board.Name,
            Cells=storage.Cells.ToList(),Grids=storage.Grids.ToList(),Network=storage.Network};
        if(!Check(()=>BoardNetwork.Validate(BoardPlacement.Validate(request,geometry),storage,geometry),"Plateau","NETWORK_STRUCTURE"))return null;
        var surfaces=BoardPlacement.Surfaces(geometry);
        var cells=storage.Cells.Select(c=>new BoardCell(c,BoardPlacement.Position(surfaces[c.SurfaceId],c.U,c.V))).ToList();
        var report=BoardNetwork.Report(cells,storage.Network,geometry);
        foreach(var x in report.Geometry.Concat(game.Game.ModeTag==GameModeTags.Quest?report.Quest:report.Rush))
            Error("Plateau",x.Code,x.Message+(x.CellId is null?"":" Case : "+x.CellId)+(x.OtherCellId is null?"":" / "+x.OtherCellId));
        // Future placeholder IDs in the old common configuration never select the live layout.
        var oldBoardId=(game.Rush?.Board??game.Quest?.Board)?.BoardLayoutVersionId;
        if(oldBoardId.HasValue)Warn("Plateau","LEGACY_LAYOUT_HINT","L'ancien champ BoardLayoutVersionId est ignoré ; la référence officielle est le plateau figé dans cette publication.");
        if(game.Quest?.Objective.FinishCellId is string oldFinish&&oldFinish!=gameplay.FinishCellId)
            Error("Objectifs Quest","FINISH_MISMATCH","L'arrivée des réglages Quest ne correspond pas à celle du plateau.");
        if(rules.Saved is null)return null;
        var layout=new BoardLayoutDraft(storage.Board,cells,storage.Grids)
        {
            Network=storage.Network,Paths=BoardNetwork.Paths(cells,storage.Network,geometry),Validation=report
        };
        return new(layout,manifest,geometry,gameplay.Saved,rules.Saved,rules.Policy,"stage-map",gameplay.FinishCellId,mechanics);
    }

    private async Task<List<PublicationChallenge>> ChallengesAsync(string mode)
    {
        if(challengeIds.Count==0)return [];
        // Recursive closure of wrappers; UNION prevents infinite cycles in corrupt data.
        var rows=(await db.QueryAsync<ChallengeRow>(Cmd("""
            WITH RECURSIVE wanted(Id) AS (
                SELECT CAST(value AS INTEGER) FROM json_each(@ids)
                UNION SELECT c.BaseChallengeId FROM Challenges c JOIN wanted w ON w.Id=c.Id WHERE c.BaseChallengeId IS NOT NULL
            )
            SELECT c.Id,c.Name,c.TypeCode,c.Revision,c.IsArchived,c.SchemaVersion,c.IdQuestionAnswer,c.IdQCMQuestion,
                c.IdMedia,c.BaseChallengeId,c.ConfigurationJson FROM Challenges c JOIN wanted w ON w.Id=c.Id ORDER BY c.Id
            """,new{ids=Ids(challengeIds)}))).ToList();
        var map=rows.ToDictionary(x=>x.Id);
        foreach(var id in challengeIds.Where(id=>!map.ContainsKey(id)))Error("Épreuves","CHALLENGE_MISSING",$"Épreuve #{id} absente.");
        var modes=(await db.QueryAsync<ModeRow>(Cmd("""
            SELECT c.Id AS Id,m.Tag FROM ChallengeModes cm JOIN GameModes m ON m.Id=cm.IdGameMode
            JOIN Challenges c ON c.Id=cm.IdChallenge WHERE c.Id IN(SELECT value FROM json_each(@ids))
            ORDER BY c.Id,m.Tag
            """,new{ids=Ids(rows.Select(x=>x.Id))}))).ToLookup(x=>x.Id,x=>x.Tag);
        var result=new List<PublicationChallenge>();
        foreach(var row in rows)
        {
            ct.ThrowIfCancellationRequested();
            var tags=modes[row.Id].ToList();
            if(row.IsArchived||!tags.Contains(mode)||row.SchemaVersion!=1)
                Error("Épreuves","CHALLENGE_INVALID",$"Épreuve #{row.Id} archivée, incompatible ou schéma inconnu.");
            if(row.BaseChallengeId is long basis&&(!map.TryGetValue(basis,out var b)||ChallengeTypeCodes.IsMechanic(b.TypeCode)||
                tags.Any(t=>!modes[basis].Contains(t))))
                Error("Épreuves","BASE_INVALID",$"Épreuve #{row.Id} : épreuve de base absente ou incompatible.");
            Specific? specific;
            try{specific=JsonSerializer.Deserialize<Specific>(row.ConfigurationJson,Options)??throw new JsonException();}
            catch(JsonException){Error("Épreuves","CHALLENGE_JSON",$"Épreuve #{row.Id} : configuration illisible.");continue;}
            Check(()=>ChallengeValidator.Validate(row.Id,new SaveChallengeRequest{ExpectedRevision=row.Revision,Name=row.Name,
                TypeCode=row.TypeCode,IsArchived=row.IsArchived,ModeTags=tags,IdQuestionAnswer=row.IdQuestionAnswer,
                IdQCMQuestion=row.IdQCMQuestion,IdMedia=row.IdMedia,BaseChallengeId=row.BaseChallengeId,
                Estimation=specific.Estimation,Video=specific.Video}),"Épreuves","CHALLENGE_STRUCTURE");
            if(row.IdQuestionAnswer is long qa)qaIds.Add(qa);
            if(row.IdQCMQuestion is long qcm)qcmIds.Add(qcm);
            if(row.IdMedia is long idMedia)mediaIds.Add(idMedia);
            result.Add(new(row.Id,row.Name,row.TypeCode,row.Revision,tags,row.IdQuestionAnswer,row.IdQCMQuestion,row.IdMedia,
                row.BaseChallengeId,specific.Estimation,specific.Video));
        }
        return result;
    }

    private async Task<List<PublicationQuestion>> QuestionsAsync(bool qcm)
    {
        var ids=qcm?qcmIds:qaIds;
        if(ids.Count==0)return [];
        var args=new{ids=Ids(ids)};
        var rows=(await db.QueryAsync<QuestionRow>(Cmd(qcm?
            "SELECT Id,Question,IdCategory FROM QCMQuestion WHERE Id IN(SELECT value FROM json_each(@ids)) ORDER BY Id":
            "SELECT Id,Question,Answer,IdCategory FROM QuestionsAnswers WHERE Id IN(SELECT value FROM json_each(@ids)) ORDER BY Id",args))).ToList();
        var kind=qcm?"QCM":"QA";
        foreach(var missing in ids.Except(rows.Select(x=>x.Id)))Error("Questions","QUESTION_MISSING",$"{kind} #{missing} introuvable.");
        var tags=(await db.QueryAsync<TagRow>(Cmd(qcm?"""
            SELECT l.IdQCM AS IdQuestion,t.Id,t.Name,t.Color FROM TagQuizz l JOIN Tags t ON t.Id=l.IdTag
            WHERE l.IdQCM IN(SELECT value FROM json_each(@ids)) ORDER BY l.IdQCM,t.Id,l.Id
            """:"""
            SELECT l.IdQuestionAnswer AS IdQuestion,t.Id,t.Name,t.Color FROM TagQuizz l JOIN Tags t ON t.Id=l.IdTag
            WHERE l.IdQuestionAnswer IN(SELECT value FROM json_each(@ids)) ORDER BY l.IdQuestionAnswer,t.Id,l.Id
            """,args))).ToLookup(x=>x.IdQuestion);
        var associations=(await db.QueryAsync<AssociationRow>(Cmd(qcm?"""
            SELECT IdQCMQuestion AS IdQuestion,Id,IdMedia,TypeDisplay FROM MediaQuizz
            WHERE IdQCMQuestion IN(SELECT value FROM json_each(@ids)) ORDER BY IdQCMQuestion,Id
            """:"""
            SELECT IdQuestionAnswer AS IdQuestion,Id,IdMedia,TypeDisplay FROM MediaQuizz
            WHERE IdQuestionAnswer IN(SELECT value FROM json_each(@ids)) ORDER BY IdQuestionAnswer,Id
            """,args))).ToLookup(x=>x.IdQuestion);
        var answers=qcm?(await db.QueryAsync<AnswerRow>(Cmd("""
            SELECT l.IdQCMQuestion AS IdQuestion,l.Id,l.IdQCMAnswer,a.Answer,l.IsTrue FROM QCMQuizz l
            JOIN QCMAnswer a ON a.Id=l.IdQCMAnswer WHERE l.IdQCMQuestion IN(SELECT value FROM json_each(@ids)) ORDER BY l.IdQCMQuestion,l.Id
            """,args))).ToLookup(x=>x.IdQuestion):Array.Empty<AnswerRow>().ToLookup(x=>x.IdQuestion);
        var result=new List<PublicationQuestion>();
        foreach(var row in rows)
        {
            ct.ThrowIfCancellationRequested();
            if(string.IsNullOrWhiteSpace(row.Question)||!qcm&&string.IsNullOrWhiteSpace(row.Answer))
                Error("Questions","QUESTION_EMPTY",$"{kind} #{row.Id} : énoncé ou réponse vide.");
            var a=answers[row.Id].ToList();
            if(qcm&&(a.Count is <2 or >8||a.Any(x=>string.IsNullOrWhiteSpace(x.Answer)||
                !string.Equals(x.IsTrue,"TRUE",StringComparison.OrdinalIgnoreCase)&&!string.Equals(x.IsTrue,"FALSE",StringComparison.OrdinalIgnoreCase))
                ||!a.Any(x=>string.Equals(x.IsTrue,"TRUE",StringComparison.OrdinalIgnoreCase))))
                Error("Questions","QCM_INVALID",$"QCM #{row.Id} : propositions ou bonnes réponses invalides.");
            var links=associations[row.Id].ToList();
            foreach(var l in links)
            {
                if(l.TypeDisplay is not ("BeforeQuestion" or "DuringQuestion" or "BeforeAnswer" or "DuringAnswer" or "AfterAnswer"))
                    Error("Médias","MEDIA_PHASE",$"{kind} #{row.Id} : phase du média #{l.IdMedia} inconnue.");
                mediaIds.Add(l.IdMedia);
            }
            categoryIds.Add(row.IdCategory);
            result.Add(new(kind,row.Id,row.Question,row.Answer,row.IdCategory,
                a.Select(x=>new PublicationAnswer(x.Id,x.IdQCMAnswer,x.Answer,string.Equals(x.IsTrue,"TRUE",StringComparison.OrdinalIgnoreCase))).ToList(),
                tags[row.Id].Select(x=>new PublicationTag(x.Id,x.Name,x.Color)).Distinct().ToList(),
                links.Select(x=>new PublicationMediaAssociation(x.Id,x.IdMedia,x.TypeDisplay,MediaKey(x.IdMedia))).ToList()));
        }
        return result;
    }

    private void ValidateChallengeContent(List<PublicationChallenge> challenges,List<PublicationQuestion> questions,
        IReadOnlyDictionary<long,MediaRow> mediaRows)
    {
        var qcm=questions.Where(x=>x.Kind=="QCM").ToDictionary(x=>x.Id);
        var qa=questions.Where(x=>x.Kind=="QA").ToDictionary(x=>x.Id);
        foreach(var c in challenges)
        {
            PublicationQuestion? q=c.IdQCMQuestion is long qid?qcm.GetValueOrDefault(qid):
                c.IdQuestionAnswer is long aid?qa.GetValueOrDefault(aid):null;
            if(q is not null&&q.Kind=="QCM")
            {
                int good=q.Answers.Count(x=>x.IsTrue);
                if((c.TypeCode is ChallengeTypeCodes.QcmSingle or ChallengeTypeCodes.TrueFalse)&&good!=1)
                    Error("Épreuves","QCM_SINGLE",$"Épreuve #{c.Id} : une seule bonne réponse requise.");
                if(c.TypeCode==ChallengeTypeCodes.QcmMultiple&&good<2)
                    Error("Épreuves","QCM_MULTIPLE",$"Épreuve #{c.Id} : deux bonnes réponses minimum.");
                if(c.TypeCode==ChallengeTypeCodes.TrueFalse)
                {
                    var labels=q.Answers.Select(x=>x.Answer.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
                    if(q.Answers.Count!=2||!(labels.SetEquals(new[]{"Vrai","Faux"})||labels.SetEquals(new[]{"True","False"})))
                        Error("Épreuves","TRUE_FALSE",$"Épreuve #{c.Id} : deux propositions Vrai/Faux requises.");
                }
            }
            if(c.TypeCode==ChallengeTypeCodes.VideoExtract&&
                (c.IdMedia is not long mid||!mediaRows.TryGetValue(mid,out var m)||!m.MediaType.Trim().Equals("Video",StringComparison.OrdinalIgnoreCase)||
                 q is null||!q.Medias.Any(x=>x.IdMedia==mid&&x.TypeDisplay is ("BeforeQuestion" or "DuringQuestion"))))
                Error("Épreuves","VIDEO_REFERENCE",$"Épreuve #{c.Id} : vidéo source non associée avant/pendant la question.");
        }
    }

    private async Task CopyMediaAsync(MediaRow row)
    {
        if(!MediaPathValidator.TryNormalize(row.Filename,out var normalized)||normalized!=row.Filename)
        {Error("Médias","MEDIA_PATH",$"Média #{row.Id} : chemin logique invalide.");return;}
        try
        {
            var info=await media.GetFileInfoAsync(normalized,ct);
            if(info is null){Error("Médias","MEDIA_MISSING",$"Média #{row.Id} absent : {row.Filename}");return;}
            var family=row.MediaType.Trim().ToLowerInvariant();
            if(family is not ("image" or "video" or "audio")||info.MimeType is null||
                !info.MimeType.StartsWith(family+"/",StringComparison.OrdinalIgnoreCase))
            {Error("Médias","MEDIA_TYPE",$"Média #{row.Id} : type MIME non reconnu ou incompatible.");return;}
            if(info.SizeBytes is <1 or >MaxAssetBytes||info.SizeBytes+assetBytes>MaxTotalAssetBytes||assets.Count>=MaxAssets)
            {Error("Médias","ASSET_LIMIT",$"Média #{row.Id} : limite de taille ou de quantité dépassée.");return;}
            await using var stream=await media.OpenReadAsync(normalized,ct);
            if(stream is null){Error("Médias","MEDIA_MISSING",$"Média #{row.Id} devenu indisponible.");return;}
            using var output=new MemoryStream((int)info.SizeBytes);
            var buffer=new byte[81920];
            while(true)
            {
                int n=await stream.ReadAsync(buffer.AsMemory(),ct);
                if(n==0)break;
                if(output.Length+n>MaxAssetBytes||assetBytes+output.Length+n>MaxTotalAssetBytes)
                {Error("Médias","ASSET_LIMIT",$"Média #{row.Id} : flux trop volumineux.");return;}
                output.Write(buffer,0,n);
            }
            if(output.Length!=info.SizeBytes)
            {Error("Médias","MEDIA_CHANGED",$"Média #{row.Id} modifié pendant la lecture. Relancer le contrôle.");return;}
            var after=await media.GetFileInfoAsync(normalized,ct);
            if(after is null||after.SizeBytes!=info.SizeBytes||after.LastModifiedUtc!=info.LastModifiedUtc||
                !string.Equals(after.MimeType,info.MimeType,StringComparison.Ordinal))
            {Error("Médias","MEDIA_CHANGED",$"Média #{row.Id} modifié pendant la lecture. Relancer le contrôle.");return;}
            AddAsset(MediaKey(row.Id),row.Id,info.Filename,row.MediaType,info.MimeType,output.ToArray());
        }
        catch(IOException){Error("Médias","MEDIA_READ",$"Média #{row.Id} : lecture impossible.");}
        catch(UnauthorizedAccessException){Error("Médias","MEDIA_READ",$"Média #{row.Id} : lecture interdite.");}
    }

    internal async Task<Candidate?> BuildAsync(long gameId,PublishedGameInfo? latest)
    {
        var definition=await db.QuerySingleOrDefaultAsync<DefinitionRow>(Cmd("""
            SELECT g.Id,g.Name,m.Tag AS ModeTag,g.DraftRevision,g.IsArchived
            FROM Games g JOIN GameModes m ON m.Id=g.IdGameMode WHERE g.Id=@gameId
            """,new{gameId}));
        if(definition is null)return null;
        GameDraft? game=null;
        if(definition.IsArchived)Error("Jeu","ARCHIVED","Jeu archivé : aucune nouvelle publication.");
        try{game=await MultimodeGameRepository.LoadDraftAsync(db,tx,gameId,ct);}
        catch(ApiConflictException e){Error("Jeu","GAME_DRAFT",e.Message);}
        catch(ApiValidationException e){Error("Jeu","GAME_DRAFT",e.Message);}
        PublicationBoard? board=null;
        var challenges=new List<PublicationChallenge>();
        var questions=new List<PublicationQuestion>();
        var categories=new List<PublicationCategory>();
        if(game is not null)
        {
            var request=new SaveMultimodeGameRequest{Name=game.Game.Name,ModeTag=game.Game.ModeTag,
                ExpectedDraftRevision=game.Game.DraftRevision,Common=game.Common,Rush=game.Rush,Quest=game.Quest,
                Arcade=game.Arcade is null?null:new SaveArcadeConfiguration{Rounds=game.Arcade.Rounds.Select(r=>new SaveGameRoundRequest
                {Position=r.Position,Questions=r.Questions.Select(q=>new SaveRoundQuestionRequest{Position=q.Position,IdQuestionAnswer=q.IdQuestionAnswer,
                    IdQCMQuestion=q.IdQCMQuestion,IdListQuestionsAnswers=q.IdListQuestionsAnswers}).ToList()}).ToList()}};
            bool valid=Check(()=>MultimodeGameValidator.Validate(gameId,request,game.Game.Author),"Jeu","GAME_STRUCTURE");
            if(valid)
            {
                if(game.Arcade is not null)
                {
                    var refs=game.Arcade.Rounds.SelectMany(r=>r.Questions).ToList();
                    qaIds.UnionWith(refs.Select(x=>x.IdQuestionAnswer).OfType<long>());
                    qcmIds.UnionWith(refs.Select(x=>x.IdQCMQuestion).OfType<long>());
                    Warn("Arcade","ARENA_EXTERNAL","L'arène Arcade reste sélectionnée par l'orchestrateur ; aucun décor Arcade n'est associé au brouillon actuel.");
                }
                else board=await BoardAsync(game);
            }
            challenges=await ChallengesAsync(game.Game.ModeTag);
            questions.AddRange(await QuestionsAsync(false));questions.AddRange(await QuestionsAsync(true));
            categories=(await db.QueryAsync<PublicationCategory>(Cmd("""
                SELECT Id,Name FROM Categories WHERE Id IN(SELECT value FROM json_each(@ids)) ORDER BY Id
                """,new{ids=Ids(categoryIds)}))).ToList();
            foreach(var id in categoryIds.Except(categories.Select(x=>x.Id)))Error("Questions","CATEGORY_MISSING",$"Catégorie #{id} absente.");
            var mediaRows=(await db.QueryAsync<MediaRow>(Cmd("""
                SELECT m.Id,m.Filename,t.Name AS MediaType FROM Medias m JOIN TypeMedia t ON t.Id=m.IdTypeMedia
                WHERE m.Id IN(SELECT value FROM json_each(@ids)) ORDER BY m.Id
                """,new{ids=Ids(mediaIds)}))).ToDictionary(x=>x.Id);
            foreach(var id in mediaIds.Except(mediaRows.Keys))Error("Médias","MEDIA_REFERENCE",$"Média #{id} absent du catalogue.");
            ValidateChallengeContent(challenges,questions,mediaRows);
            foreach(var row in mediaRows.Values.OrderBy(x=>x.Id))await CopyMediaAsync(row);
            if(game.Arcade is null&&board is null)Error("Plateau","BOARD_INCOMPLETE","Plateau et règles publiables non disponibles.");
        }
        string? json=null,hash=null;
        if(!bad&&game is not null)
        {
            var snapshot=new GamePublicationSnapshot(1,new(game.Game.Id,game.Game.Name,game.Game.ModeTag,game.Game.DraftRevision),
                game.Common,game.Arcade,game.Rush,game.Quest,board,challenges,questions,categories,assets.OrderBy(x=>x.Key,StringComparer.Ordinal).ToList());
            json=JsonSerializer.Serialize(snapshot,Options);
            var bytes=Encoding.UTF8.GetBytes(json);
            if(bytes.Length>MaxJsonBytes){json=null;Error("Jeu","SNAPSHOT_LIMIT","Instantané JSON supérieur à 32 Mio.");}
            else hash=Hash(bytes);
        }
        if(omitted>0)issues.Add(new(bad?"Error":"Warning","Contrôles","MORE",$"{omitted} autres anomalies non affichées."));
        return new(new(gameId,definition.Name,definition.ModeTag,definition.DraftRevision,issues,
            new(questions.Count,challenges.Count,board?.Layout.Cells.Count??0,assets.Count,assetBytes),hash,latest),
            json,blobs,assets);
    }
}
