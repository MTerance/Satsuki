using System.Text.RegularExpressions;
using AkibaQuiz.Contracts;
using AkibaQuiz.Contracts.Models;
using AkibaQuiz.Contracts.Models.Boards;

namespace AkibaQuiz.Application.Validation;

public static class BoardMechanicRules
{
    public const int MaxDefinitions=500;
    public const int MaxRequestBytes=128*1024;
    public static readonly string[] Kinds=["Object","Bonus","Malus","Event"];
    public static readonly string[] TriggerSources=["Cell","Manual","Random","TurnStart","TurnEnd"];
    public static readonly string[] Scopes=["Player","Group","Zone","Board"];
    public static readonly string[] Metrics=["TurnNumber","RemainingSeconds","PlayerCount","ActiveScore","ScoreGap","EligiblePlayers"];
    public static readonly string[] Operators=["Eq","Gte","Lte"];
    public static readonly string[] Mascots=["Satsuki","Reika","Momo"];
    private static MechanicNumberSpec Num(string k,string label,long min,long max,long d)=>new(k,label,min,max,d);
    private static MechanicNumberSpec Points(string key="Points",long d=10)=>Num(key,"Points",1,100000,d);
    private static MechanicNumberSpec Count(string key="Count",long d=1,long max=100)=>Num(key,"Nombre",1,max,d);
    private static MechanicNumberSpec Mult(long d=200)=>Num("MultiplierPercent","Multiplicateur (%)",100,1000,d);
    private static MechanicNumberSpec Turns(long d=2)=>Num("DurationTurns","Durée (tours)",1,100,d);
    private static MechanicNumberSpec Seconds(long d=30)=>Num("DurationSeconds","Durée (secondes)",1,3600,d);
    private static MechanicTypeSpec O(string code,string name,string desc,params MechanicNumberSpec[] n)=>new("Object",code,name,desc,n);
    private static MechanicTypeSpec E(string code,string name,string desc,MechanicNumberSpec[] n,
        int min=0,int max=0,int minCat=0,int maxCat=0,string? scope=null,bool manual=false,bool cellOnly=false)
        =>new("Event",code,name,desc,n,min,max,minCat,maxCat,scope,manual,cellOnly);
    // Closed handler types; administrators may create variants, not arbitrary executable code.
    public static readonly IReadOnlyList<MechanicTypeSpec> Types=[
        O("SECOND_DIE","Second dé","Ajouter un second dé."),
        O("TELEPORT","Téléportation","Déplacement vers une case admissible."),
        O("SWAP_POSITION","Échange de position","Échanger les positions de deux joueurs."),
        O("EXTRA_TURN","Tour supplémentaire","Accorder immédiatement un tour supplémentaire."),
        O("SECOND_CHANCE","Seconde chance","Nouvelle tentative sur une épreuve."),
        O("CHANGE_QUESTION","Changement de question","Remplacer la question."),
        O("CHANGE_CATEGORY","Changement de catégorie","Choisir une autre catégorie."),
        O("DOUBLE_REWARD","Double récompense","Doubler la récompense.",Num("MultiplierPercent","Multiplicateur (%)",200,200,200)),
        O("TRANSFORM_CELL","Transformation de case","Transformation temporaire.",Turns()),
        new("Bonus","ADD_POINTS","Gain de points","Créditer les points.",[Points()]),
        new("Bonus","RANDOM_ITEM","Objet aléatoire","Tirage d'un objet compatible non possédé.",[]),
        new("Malus","LOSE_POINTS","Perte de points","Retirer des points.",[Points()]),
        new("Malus","FORCE_DIFFICULTY","Difficulté imposée","Imposer une difficulté.",[Num("Difficulty","Difficulté",1,10,7)]),
        new("Malus","FORCE_MOVEMENT","Déplacement forcé","Déplacement obligatoire.",[Num("Steps","Cases",1,100,2)]),
        new("Malus","FORCE_CATEGORY","Catégorie imposée","Imposer la catégorie.",[],0,0,1,1),
        E("CADEAU_MOMO","Cadeau de Momo","Un joueur reçoit un objet aléatoire ; doublon converti en points.",[Points("DuplicatePoints")],scope:"Player"),
        E("RASSEMBLEMENT","Rassemblement","Tous les joueurs : téléportation, épreuve collective sans duel, retour aux positions.",[Seconds()],1,30,scope:"Board"),
        E("INVASION_BONUS","Invasion de bonus","Cases aléatoires transformées temporairement ; bonus unique puis restauration.",[Count("CellCount",3),Turns()],scope:"Board"),
        E("RENOUVELLEMENT","Renouvellement","Réapprovisionner les cases quiz épuisées ; questions inédites, illimité temporaire.",[Turns()],1,30,scope:"Board"),
        E("CASE_EXCEPTIONNELLE","Case exceptionnelle","Une case de référence, épreuve tirée, récompense multipliée.",[Mult()],1,30,scope:"Zone",cellOnly:true),
        E("GRAND_QUIZ","Grand Quiz","Tous les joueurs, questions configurables, sans pénalité ni objets.",[Count("QuestionCount",3,30),Seconds()],1,30,scope:"Board"),
        E("GRANDE_ENCHERE","Grande enchère","Tous, joueur actif prioritaire ; multiplicateur de récompense.",[Mult(),Seconds()],1,30,scope:"Board"),
        E("DUEL_CHAMPIONS","Duel des champions","Meilleurs classés, duel sans pénalité.",[Count("MinPlayers",2,8),Count("QuestionCount",3,30),Mult()],1,30,scope:"Group"),
        E("DEFI_OUTSIDERS","Défi des outsiders","Éligibilité au classement, égalités incluses ; scores identiques non éligibles.",[Count("MinPlayers",2,8),Count("QuestionCount",3,30),Mult()],1,30,scope:"Group"),
        E("DEFI_REIKA","Défi de Reika","Épreuve collective difficile ; pénalité et effet persistant facultatif.",[Num("DifficultyMin","Difficulté minimale",1,10,7),Num("DifficultyMax","Difficulté maximale",1,10,10),Seconds(),Mult(),Num("PenaltyPoints","Pénalité",0,100000,10),Num("DurationTurns","Persistance (0 = non)",0,100,0)],1,30,scope:"Board"),
        E("CHOIX_SATSUKI","Choix de Satsuki","Vote masqué sur quatre catégories ; gagnante prioritaire au malus.",[Turns()],0,0,4,4,scope:"Board"),
        E("SURPRISE_MOMO","Surprise de Momo","Un effet positif ou négatif pour tous les joueurs admissibles.",[],scope:"Board"),
        E("ROULETTE_EVENEMENTIELLE","Roulette événementielle","Tirage équiprobable par type puis configuration ; sans récursion.",[],scope:"Board"),
        E("INTERVENTION_GM","Intervention du GM","Déclenchement manuel, sans critères ordinaires mais avec récupération et limite.",[],manual:true)
    ];
    public static bool CodeValid(string? code)=>code is {Length:>0 and <=64}&&Regex.IsMatch(code,@"\A[A-Z0-9][A-Z0-9_]*\z");
    private static void Require(bool valid,string message){if(!valid)throw new ApiValidationException(message);}
    public static void ValidateCode(string? code)=>Require(CodeValid(code),"Code de mécanique invalide.");
    private static bool Unique<T>(List<T>? values,int max)=>values is not null&&values.Count<=max&&values.Distinct().Count()==values.Count;
    public static MechanicTypeSpec Validate(string code,SaveBoardMechanicRequest r)
    {
        ValidateCode(code);
        Require(r.ExpectedRevision>=0&&r.ExpectedRevision<long.MaxValue,"Révision invalide.");
        Require(r.Name is not null&&r.Name.Trim().Length is >=1 and <=120&&r.Description is not null&&r.Description.Length<=2000,"Nom ou description invalide.");
        var spec=Types.SingleOrDefault(x=>x.Kind==r.Kind&&x.Type==r.Type);
        Require(spec is not null,"Famille ou type de mécanique inconnu.");
        var cfg=r.Configuration;
        Require(cfg is not null,"Configuration obligatoire.");
        Require(Unique(cfg!.ModeTags,2)&&cfg.ModeTags.Count>0&&cfg.ModeTags.All(BoardGameplayRules.IsBoardMode),"Choisir Rush et/ou Quest.");
        Require(cfg.Numbers is not null&&cfg.Numbers.Count<=spec!.Numbers.Count,"Paramètres numériques invalides.");
        foreach(var (key,value) in cfg.Numbers!)
        {
            var n=spec!.Numbers.SingleOrDefault(x=>x.Key==key);
            Require(n is not null&&value>=n.Minimum&&value<=n.Maximum,$"Paramètre {key} invalide.");
        }
        Require(Unique(cfg.ChallengeIds,spec!.MaxChallenges)&&cfg.ChallengeIds.All(x=>x>0),"Références d'épreuves invalides.");
        Require(Unique(cfg.CategoryIds,spec.MaxCategories)&&cfg.CategoryIds.All(x=>x>0),"Références de catégories invalides.");
        if(cfg.Numbers.TryGetValue("DifficultyMin",out var min)&&cfg.Numbers.TryGetValue("DifficultyMax",out var max))
            Require(min<=max,"Plage de difficulté incohérente.");
        if(r.Kind!="Event")Require(cfg.Trigger is null,"Déclencheurs réservés aux événements.");
        else
        {
            var t=cfg.Trigger;
            Require(t is not null,"Déclencheur obligatoire.");
            Require(Unique(t!.Sources,TriggerSources.Length)&&t.Sources.Count>0&&t.Sources.All(TriggerSources.Contains),"Sources de déclenchement invalides.");
            Require(!spec.ManualOnly||t.Sources.SequenceEqual(new[]{"Manual"}),"Intervention GM : source manuelle uniquement.");
            Require(!spec.CellOnly||t.Sources.SequenceEqual(new[]{"Cell"}),"Case exceptionnelle : affecter une case, source Cell uniquement dans G.");
            Require(Scopes.Contains(t.Scope)&&(spec.FixedScope is null||t.Scope==spec.FixedScope),"Portée invalide.");
            Require(Mascots.Contains(t.Mascot)&&!string.IsNullOrWhiteSpace(t.Announcement)&&t.Announcement.Length<=500,"Mascotte et annonce obligatoires.");
            Require((t.Logic is "All" or "Any")&&t.Conditions is not null&&t.Conditions.Count<=10,"Conditions invalides.");
            foreach(var c in t.Conditions)
            {
                Require(c is not null&&Metrics.Contains(c.Metric)&&Operators.Contains(c.Operator),"Condition inconnue.");
                long limit=c!.Metric is "PlayerCount" or "EligiblePlayers"?8: c.Metric=="RemainingSeconds"?86400:1000000000;
                long lower=c.Metric=="ActiveScore"?-1000000000:0;
                Require(c.Value>=lower&&c.Value<=limit,"Seuil de condition invalide.");
            }
            Require((t.CooldownTurns is >=0 and <=10000)&&(t.MaxOccurrences is null or (>=1 and <=10000)),"Récupération / limite invalide.");
            Require(t.Sources.Contains("Random")?t.RandomChancePercent is >=1 and <=100:t.RandomChancePercent is null,"Probabilité réservée au déclenchement aléatoire.");
        }
        return spec;
    }
    public static List<string> Incomplete(MechanicTypeSpec spec,MechanicConfiguration cfg)
    {
        var issues=new List<string>();
        foreach(var n in spec.Numbers)if(!cfg.Numbers.ContainsKey(n.Key))issues.Add($"Paramètre requis : {n.Label}.");
        if(cfg.ChallengeIds.Count<spec.MinChallenges)issues.Add($"Au moins {spec.MinChallenges} épreuve(s) nécessaire(s).");
        if(cfg.CategoryIds.Count<spec.MinCategories)issues.Add($"Au moins {spec.MinCategories} catégorie(s) nécessaire(s).");
        return issues;
    }
    public static void ValidateReference(MechanicReference? reference)
        =>Require(reference is not null&&CodeValid(reference.Code)&&reference.Revision>0,"Référence de mécanique invalide.");
    // A bank can replace only the catalogue challenge list. No other validation is bypassed.
    public static bool AcceptsBank(BoardMechanicDefinition d)
    {
        var spec=Types.SingleOrDefault(x=>x.Kind==d.Kind&&x.Type==d.Type);
        return d.Kind=="Event"&&!d.IsArchived&&spec is {MinChallenges:>0}&&
            d.Issues.All(x=>x==$"Au moins {spec.MinChallenges} épreuve(s) nécessaire(s)."||
                x.StartsWith("Épreuve #",StringComparison.Ordinal));
    }
    public static int MinimumBankSize(BoardMechanicDefinition d)
    {
        var spec=Types.Single(x=>x.Kind==d.Kind&&x.Type==d.Type);
        return (int)Math.Max(spec.MinChallenges,d.Configuration.Numbers.GetValueOrDefault("QuestionCount",1L));
    }
    public static List<string> ReferenceIssues(BoardGameplayConfiguration cfg,string mode,IReadOnlyList<BoardMechanicDefinition> items,
        BoardGameplayEditor? editor=null,List<BoardCellIssue>? cellIssues=null)
    {
        var map=items.ToDictionary(x=>x.Code,StringComparer.Ordinal);
        var issues=new List<string>();
        var bankRefs=cfg.EventBankReferences??[];
        var used=cfg.Cells.Where(x=>x.Kind=="Event").Select(x=>x.Effect?.Catalog)
            .OfType<MechanicReference>().Concat(cfg.EnabledEvents).ToHashSet();
        foreach(var r in bankRefs)
            if(!used.Contains(r))issues.Add($"Source banque orpheline : {r.Code}.");
        void Check(string code,long? rev,string kind,bool cell,bool global,string? cellId=null)
        {
            void Add(string message)
            {
                if(cellId is not null&&editor is not null&&cellIssues is not null)
                {
                    var issue=new BoardCellIssue(cellId,"CELL_MECHANIC",$"Case {BoardGameplayRules.CellLabel(editor,cellId)} : {message}");
                    cellIssues.Add(issue);issues.Add(issue.Message);
                }
                else issues.Add(message);
            }
            var fromBank=rev.HasValue&&bankRefs.Any(x=>x.Code==code&&x.Revision==rev.Value);
            if(!map.TryGetValue(code,out var d)||d.Kind!=kind||
                (fromBank?!AcceptsBank(d):!d.IsSelectable)||!d.Configuration.ModeTags.Contains(mode))
            {Add($"Mécanique {code} absente, archivée, incomplète ou incompatible.");return;}
            if(fromBank&&(cfg.QuestionBank?.ChallengeIds.Count??0)<MinimumBankSize(d))
                Add($"Événement {code} : banque insuffisante ({MinimumBankSize(d)} épreuves nécessaires).");
            if(rev.HasValue&&rev!=d.Revision)Add($"Mécanique {code} : révision modifiée, sélectionner de nouveau.");
            if(kind=="Event"&&cell&&!d.Configuration.Trigger!.Sources.Contains("Cell"))Add($"Événement {code} non déclenchable sur une case.");
            if(global&&!d.Configuration.Trigger!.Sources.Any(s=>s!="Cell"))Add($"Événement {code} uniquement sur case.");
        }
        foreach(var c in cfg.Cells)
        {
            if(c.Effect?.Catalog is { } reference)Check(reference.Code,reference.Revision,c.Kind,true,false,c.CellId);
            else if(c.Kind=="Event"&&c.Effect?.EventCode is string code)Check(code,null,"Event",true,false,c.CellId);
        }
        foreach(var reference in cfg.EnabledEvents)Check(reference.Code,reference.Revision,"Event",false,true);
        return issues.Distinct().ToList();
    }
}
