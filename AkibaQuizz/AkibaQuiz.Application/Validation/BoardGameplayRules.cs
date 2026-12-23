using AkibaQuiz.Contracts;
using AkibaQuiz.Contracts.Models;
using AkibaQuiz.Contracts.Models.Boards;
using System.Text.RegularExpressions;

namespace AkibaQuiz.Application.Validation;

public static class BoardGameplayRules
{
    public const int MaxRequestBytes=2*1024*1024;
    public const int MaxSequence=30;
    public const int MaxBankSize=25000;
    public static bool IsBoardMode(string mode)=>mode is GameModeTags.Rush or GameModeTags.Quest;
    private static void Require(bool valid,string message)
    { if(!valid)throw new ApiValidationException(message); }
    private static bool Code(string? s)=>s is {Length:>0 and <=64}&&Regex.IsMatch(s,@"\A[A-Z0-9][A-Z0-9_]*\z");
    private static bool StableId(string? s)=>s is {Length:36}&&Guid.TryParseExact(s,"D",out var id)&&id.ToString("D")==s;
    public static void ValidateRequest(SaveBoardGameplayRequest r)
    {
        Require(r.IdBoard>0&&r.ExpectedBoardRevision>0&&r.ExpectedGameRevision>0&&r.ExpectedRevision>=0,"Révisions invalides.");
        Require(r.Configuration is not null,"Configuration obligatoire.");
        var c=r.Configuration!;
        if(c.QuestionBank is { } bank)
        {
            Require(bank.ChallengeIds is not null&&bank.ChallengeIds.Count<=MaxBankSize&&
                bank.ChallengeIds.All(x=>x>0)&&bank.ChallengeIds.Distinct().Count()==bank.ChallengeIds.Count,
                "Banque : identifiants invalides ou dupliqués.");
            Require(bank.WhenExhausted is "Neutral" or "Repeat","Politique de fin de banque inconnue.");
        }
        if(c.EventBankReferences is { } bankEvents)
        {
            Require(bankEvents.Count<=BoardMechanicRules.MaxDefinitions,"Trop de sources événementielles.");
            foreach(var reference in bankEvents)BoardMechanicRules.ValidateReference(reference);
            Require(bankEvents.Select(x=>x.Code).Distinct(StringComparer.Ordinal).Count()==bankEvents.Count,
                "Source événementielle en double.");
            Require(bankEvents.Count==0||c.QuestionBank?.ChallengeIds.Count>0,"Une banque non vide est nécessaire aux événements.");
        }
        Require(c.Cells is not null&&c.Cells.Count<=2000&&c.QuestBindings is not null&&c.QuestBindings.Count<=2000,"Nombre de cases ou d'étapes invalide.");
        var used=new HashSet<string>(StringComparer.Ordinal);
        foreach(var cell in c.Cells!)
        {
            Require(cell is not null&&StableId(cell.CellId)&&used.Add(cell.CellId),"Identifiant de case invalide ou dupliqué.");
            Require(cell!.Kind is "Neutral" or "Challenge" or "Bonus" or "Malus" or "Event","Type de case inconnu.");
            Require(cell.ChallengeIds is not null&&cell.ChallengeIds.Count<=MaxSequence&&cell.ChallengeIds.All(x=>x>0),"Séquence d'épreuves invalide.");
            Require(cell.MaxActivations is null or (>=1 and <=10000),"Limite d'activations invalide.");
            Require(cell.Exhaustion is "Neutral" or "Repeat" or "Bank","Politique de fin de séquence inconnue.");
            Require(cell.Exhaustion!="Bank"||c.QuestionBank?.ChallengeIds.Count>0,
                "Le réapprovisionnement nécessite une banque non vide.");
            if(cell.Kind=="Challenge")
            {
                Require(cell.ChallengeIds!.Count>0&&cell.Effect is null,"Une case Épreuve nécessite une séquence et aucun effet.");
            }
            else
            {
                Require(cell.ChallengeIds!.Count==0&&cell.Exhaustion=="Neutral","Séquence réservée aux cases Épreuve.");
                if(cell.Kind=="Neutral")Require(cell.Effect is null&&cell.MaxActivations is null,"Une case neutre ne porte aucun effet.");
                else ValidateEffect(cell.Kind,cell.Effect);
            }
        }
        Require(c.EnabledEvents is not null&&c.EnabledEvents.Count<=BoardMechanicRules.MaxDefinitions,"Liste d'événements invalide.");
        foreach(var reference in c.EnabledEvents!)BoardMechanicRules.ValidateReference(reference);
        Require(c.EnabledEvents!.Select(x=>x.Code).Distinct(StringComparer.Ordinal).Count()==c.EnabledEvents.Count,"Événement global en double.");
        used.Clear();
        foreach(var b in c.QuestBindings!)
            Require(b is not null&&!string.IsNullOrWhiteSpace(b.StageId)&&b.StageId.Length<=200&&used.Add(b.StageId)
                &&StableId(b.CellId)&&Code(b.TokenCode),"Affectation Quest invalide ou étape en double.");
    }
    private static void ValidateEffect(string kind,BoardCellEffect? e)
    {
        Require(e is not null,"Effet obligatoire.");
        if(e!.Code=="CATALOG")
        {
            Require(e.Amount is null&&e.CategoryId is null&&e.EventCode is null,"Référence catalogue sans paramètres directs.");
            BoardMechanicRules.ValidateReference(e.Catalog);return;
        }
        Require(e.Catalog is null,"Référence catalogue réservée au code CATALOG.");
        var empty=e.CategoryId is null&&e.EventCode is null;
        bool valid=kind switch
        {
            "Bonus"=>e.Code switch
            {
                "ADD_POINTS"=>empty&&e.Amount is >=1 and <=100000,
                "RANDOM_ITEM"=>empty&&e.Amount is null,
                _=>false
            },
            "Malus"=>e.Code switch
            {
                "LOSE_POINTS"=>empty&&e.Amount is >=1 and <=100000,
                "FORCE_DIFFICULTY"=>empty&&e.Amount is >=1 and <=10,
                "FORCE_MOVEMENT"=>empty&&e.Amount is >=1 and <=100,
                "FORCE_CATEGORY"=>e.CategoryId is >0&&e.Amount is null&&e.EventCode is null,
                _=>false
            },
            "Event"=>e.Code=="EVENT"&&e.Amount is null&&e.CategoryId is null&&Code(e.EventCode),
            _=>false
        };
        Require(valid,"Effet ou paramètres incompatibles avec le type de case.");
    }
    // Structural errors prevent saving. Lack of complete objectives is a draft warning.
    public static List<string> Issues(BoardGameplayEditor editor,BoardGameplayConfiguration config,
        ISet<long> challenges,ISet<long> categories,bool structuralOnly=false,bool includeCells=true)
    {
        var issues=new List<string>();
        foreach(var id in config.QuestionBank?.ChallengeIds??[])
            if(!challenges.Contains(id))issues.Add($"Banque : épreuve #{id} absente, archivée ou incompatible.");
        var cells=editor.Cells.ToDictionary(c=>c.CellId,StringComparer.Ordinal);
        var stages=editor.QuestStages.ToDictionary(s=>s.Id,StringComparer.Ordinal);
        if(includeCells)issues.AddRange(CellIssues(editor,config,challenges,categories).Select(x=>x.Message));
        var collectTokens=new HashSet<string>(StringComparer.Ordinal);
        if(editor.Game.ModeTag!=GameModeTags.Quest&&config.QuestBindings.Count>0)issues.Add("Les objectifs Quest sont interdits en Rush.");
        foreach(var b in config.QuestBindings)
        {
            if(!stages.TryGetValue(b.StageId,out var stage)){issues.Add($"Étape Quest absente : {b.StageId}.");continue;}
            if(!cells.TryGetValue(b.CellId,out var p)||p.Role!="Normal")issues.Add($"Étape {b.StageId} : choisir une case normale du plateau.");
            if(stage.Kind=="collect")collectTokens.Add(b.TokenCode);
        }
        if(!structuralOnly)
        {
            if(config.QuestionBank is {ChallengeIds.Count:0})issues.Add("La banque du jeu est vide.");
            if(includeCells)
                foreach(var c in config.Cells.Where(c=>c.Kind=="Challenge"&&c.ChallengeIds.Count<2))
                    issues.Add($"Case {CellLabel(editor,c.CellId)} : prévoir plusieurs épreuves.");
            if(editor.Board is null)issues.Add("Aucun plateau associé.");
            if(editor.Cells.Count(c=>c.Role=="Start")!=1)issues.Add("Prévoir exactement un départ.");
            if(editor.Game.ModeTag==GameModeTags.Quest)
            {
                if(editor.Cells.Count(c=>c.Role=="Finish")!=1)issues.Add("Quest nécessite exactement une arrivée.");
                if(!editor.QuestStages.Any(s=>s.Kind=="collect")||!editor.QuestStages.Any(s=>s.Kind=="unlock"))
                    issues.Add("Définir au moins une étape de collecte et une étape de déblocage dans les réglages Quest, puis les affecter aux cases.");
                foreach(var s in editor.QuestStages.Where(s=>!config.QuestBindings.Any(b=>b.StageId==s.Id)))
                    issues.Add($"Étape non affectée : {s.Label??s.Id}.");
                foreach(var b in config.QuestBindings)
                    if(stages.TryGetValue(b.StageId,out var s)&&s.Kind=="unlock"&&!collectTokens.Contains(b.TokenCode))
                        issues.Add($"Jeton {b.TokenCode} : aucune collecte associée au déblocage.");
            }
        }
        return issues.Distinct().ToList();
    }

    public static string CellLabel(BoardGameplayEditor editor,string id)
    {
        var index=editor.Cells.ToList().FindIndex(c=>c.CellId==id);
        if(index<0)return "supprimée du plateau";
        var cell=editor.Cells[index];
        return string.IsNullOrWhiteSpace(cell.Label)?$"n° {index+1}":cell.Label;
    }
    // A missing entry cannot be counted as a distinct source. Wrapped challenges
    // use the underlying QA/QCM identity supplied by the catalogue.
    public static List<BoardCellIssue> CellIssues(BoardGameplayEditor editor,BoardGameplayConfiguration config,
        ISet<long> challenges,ISet<long> categories,IReadOnlyList<BoardBankEntry>? entries=null)
    {
        var result=new List<BoardCellIssue>();
        var physical=editor.Cells.Select((cell,index)=>(cell,index)).ToDictionary(x=>x.cell.CellId,StringComparer.Ordinal);
        var sourceEntries=entries?.ToDictionary(x=>x.Id);
        foreach(var c in config.Cells)
        {
            bool exists=physical.TryGetValue(c.CellId,out var placement);
            var label=!exists?"supprimée du plateau":string.IsNullOrWhiteSpace(placement.cell.Label)?$"n° {placement.index+1}":placement.cell.Label;
            void Add(string code,string message,int? actual=null,int? required=null)
                =>result.Add(new(c.CellId,code,$"Case {label} : {message}",actual,required));
            if(!exists){Add("CELL_MISSING","affectation orpheline à retirer.");continue;}
            var p=placement.cell;
            if((p.Role=="Start"||p.Role=="Finish"&&editor.Game.ModeTag==GameModeTags.Quest)&&c.Kind!="Neutral")
                Add("CELL_SPECIAL","elle doit rester neutre.");
            foreach(var id in c.ChallengeIds.Distinct())
                if(!challenges.Contains(id))Add("CELL_CHALLENGE",$"épreuve #{id} absente, archivée ou incompatible.");
            if(c.Effect?.CategoryId is long cat&&!categories.Contains(cat))Add("CELL_CATEGORY",$"catégorie #{cat} absente.");
            if(sourceEntries is null||c.Kind!="Challenge")continue;
            if(c.MaxActivations is int limit&&limit<c.ChallengeIds.Count)
                Add("ACTIVATION_LIMIT",$"limite d'activations {limit}, minimum {c.ChallengeIds.Count} (longueur de la séquence).",limit,c.ChallengeIds.Count);
            var count=c.ChallengeIds.Where(id=>challenges.Contains(id)&&sourceEntries.ContainsKey(id)).Select(id=>sourceEntries[id])
                .Select(x=>x.IdQuestionAnswer.HasValue?("QA",x.IdQuestionAnswer.Value):
                    x.IdQCMQuestion.HasValue?("QCM",x.IdQCMQuestion.Value):("CH",x.Id)).Distinct().Count();
            if(count<2)Add("DISTINCT_QUESTIONS",$"{count}/2 questions sources distinctes. Ajouter une autre question source.",count,2);
        }
        return result;
    }

}
