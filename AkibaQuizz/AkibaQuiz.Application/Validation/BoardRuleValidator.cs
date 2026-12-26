using AkibaQuiz.Contracts;
using AkibaQuiz.Contracts.Models;
using AkibaQuiz.Contracts.Models.Boards;

namespace AkibaQuiz.Application.Validation;

public static class BoardRuleValidator
{
    public const int MaxRequestBytes=512*1024;
    public const int MaxObjectPool=100;
    public const int MaxDuelPool=100;
    public const int MaxRewards=2000;
    private static void Require(bool valid,string message)
    { if(!valid)throw new ApiValidationException(message); }
    private static bool Range(int? value,int min,int max)=>value is null||value>=min&&value<=max;
    public static void ValidateId(long id)=>Require(id>0,"Identifiant de jeu invalide.");
    public static BoardRuleConfiguration Default(string mode)
        =>new(){RushFinale=mode==GameModeTags.Rush?new():null,QuestProgress=mode==GameModeTags.Quest?new():null};
    public static BoardRulePolicy Policy(string mode)
        =>new(1,new(),new(),new(),new(),new(),new(),new(),
            new(mode==GameModeTags.Rush?"HighestScoreAtTimeLimit":"TimedQuestCollectUnlockArrival",
                mode==GameModeTags.Quest,mode==GameModeTags.Quest,ArrivalCountsOnPassage:mode==GameModeTags.Quest,
                TieBreakOrder:mode==GameModeTags.Rush?new[]{"ScoreDescending","SoloDuelWinsDescending","CorrectAnswersDescending"}:null));
    public static void ValidateRequest(SaveBoardRulesRequest r)
    {
        Require(r.ExpectedGameRevision>0&&r.ExpectedBoardId>0&&r.ExpectedBoardRevision>0&&r.ExpectedGameplayRevision>0
            &&r.ExpectedRevision>=0&&r.ExpectedRevision<long.MaxValue,"Révisions invalides.");
        Validate(r.Configuration);
    }
    public static void Validate(BoardRuleConfiguration? c)
    {
        Require(c is not null,"Configuration obligatoire.");
        Require(c!.Movement is not null&&c.Turns is not null&&c.Inventory is not null&&c.Economy is not null&&c.Duels is not null,
            "Sections de règles obligatoires.");
        Require(c.Movement.DiceFaces is >=2 and <=100,"Dé : 2 à 100 faces.");
        var t=c.Turns;
        Require(Range(t.RollTimeoutSeconds,1,3600)&&Range(t.JunctionTimeoutSeconds,1,3600)&&
            Range(t.ChallengeTimeoutSeconds,1,3600)&&Range(t.InterceptionTimeoutSeconds,1,3600),"Temps d'action : 1 à 3600 secondes.");
        var pool=c.Inventory.ObjectPool;
        Require(pool is not null&&pool.Count<=MaxObjectPool,"Pool d'objets invalide (100 maximum).");
        foreach(var x in pool!)BoardMechanicRules.ValidateReference(x);
        Require(pool.Select(x=>x.Code).Distinct(StringComparer.Ordinal).Count()==pool.Count,"Code d'objet en double.");
        var e=c.Economy;
        Require(e.PointsPerDifficultyLevel is >=1 and <=100000&&Range(e.DefaultDifficulty,1,10),"Barème ou difficulté invalide.");
        Require(e.ChallengeRewards is not null&&e.ChallengeRewards.Count<=MaxRewards,"Trop de barèmes d'épreuve.");
        var ids=new HashSet<long>();
        foreach(var x in e.ChallengeRewards!)
        {
            Require(x is not null&&x.ChallengeId>0&&ids.Add(x.ChallengeId),"Référence d'épreuve invalide ou dupliquée.");
            Require(Range(x!.Difficulty,1,10)&&x.MultiplierPercent is >=1 and <=1000,"Difficulté ou multiplicateur d'épreuve invalide.");
            Require((x.SpeedBonusPoints is null)==(x.SpeedBonusWindowSeconds is null)
                &&Range(x.SpeedBonusPoints,1,100000)&&Range(x.SpeedBonusWindowSeconds,1,3600),
                "Bonus de rapidité : points et fenêtre doivent être renseignés ensemble.");
        }
        var d=c.Duels;
        Require(d.Source is null or "Specific" or "Bank","Source de duel inconnue.");
        Require(d.Source!="Bank"||d.ChallengeIds is {Count:0},"Le duel sur banque ne porte pas de liste spécifique.");
        Require(d.LoserPenaltyPoints is >=0 and <=100000&&d.RewardMultiplierPercent is >=1 and <=1000,"Barème de duel invalide.");
        Require(d.ChallengeIds is not null&&d.ChallengeIds.Count<=MaxDuelPool&&d.ChallengeIds.All(x=>x>0)
            &&d.ChallengeIds.Distinct().Count()==d.ChallengeIds.Count,"Pool d'épreuves de duel invalide.");
        if(c.RushFinale is {} f)
            Require(f.Enabled?(f.AdvantageThresholdPoints is null or (>=1 and <=1000000000)):f.AdvantageThresholdPoints is null,
                "Seuil d'avantage réservé à une finale Rush activée.");
        if(c.QuestProgress is {} quest)
        {
            var rewards=quest.ArrivalRewardsByRank;
            Require(rewards is not null&&rewards.Count<=8&&rewards.All(x=>x is >=0 and <=100000),"Récompenses d'arrivée Quest invalides.");
            if(rewards!.Count>0)Require(rewards[0]>0,"La première récompense d'arrivée doit être positive.");
            for(int i=1;i<rewards.Count;i++)
                Require(rewards[i]<rewards[i-1]||rewards[i]==0&&rewards[i-1]==0,
                    "Récompenses Quest dégressives par rang (zéro autorisé en fin de liste).");
        }
    }
    public static void ValidateModeAndTime(BoardRuleConfiguration c,string mode,int? turnLimit,int maximumPlayers)
    {
        Require(BoardGameplayRules.IsBoardMode(mode),"Seuls Rush et Quest utilisent ces règles.");
        Require((mode==GameModeTags.Rush)==(c.RushFinale is not null)&&(mode==GameModeTags.Quest)==(c.QuestProgress is not null),
            "Configuration de victoire incompatible avec le mode.");
        Require(c.QuestProgress is null||c.QuestProgress.ArrivalRewardsByRank.Count<=maximumPlayers,
            "Trop de rangs de récompense Quest pour le nombre maximal de joueurs.");
        var t=c.Turns;
        if(turnLimit is int limit)
            Require(new[]{t.RollTimeoutSeconds,t.JunctionTimeoutSeconds,t.ChallengeTimeoutSeconds,t.InterceptionTimeoutSeconds}
                .All(v=>v is null||v<=limit),"Une durée d'action dépasse la durée maximale du tour.");
        if(t.ChallengeTimeoutSeconds is int challengeLimit)
            Require(c.Economy.ChallengeRewards.All(x=>x.SpeedBonusWindowSeconds is null||x.SpeedBonusWindowSeconds<=challengeLimit),
                "Une fenêtre de bonus de rapidité dépasse le temps de réponse.");
    }
    public static List<string> ReferenceIssues(BoardRuleConfiguration c,string mode,
        IReadOnlyList<BoardMechanicDefinition> mechanics,ISet<long> challenges)
    {
        var issues=new List<string>();
        var objects=mechanics.Where(x=>x.Kind=="Object").ToDictionary(x=>x.Code,StringComparer.Ordinal);
        foreach(var r in c.Inventory.ObjectPool)
        {
            if(!objects.TryGetValue(r.Code,out var x)||!x.IsSelectable||!x.Configuration.ModeTags.Contains(mode))
                issues.Add($"Objet {r.Code} absent, archivé, incomplet ou incompatible.");
            else if(x.Revision!=r.Revision)issues.Add($"Objet {r.Code} : révision modifiée, sélectionner de nouveau.");
        }
        foreach(var id in c.Duels.ChallengeIds.Concat(c.Economy.ChallengeRewards.Select(x=>x.ChallengeId)).Distinct())
            if(!challenges.Contains(id))issues.Add($"Épreuve #{id} absente, archivée ou incompatible.");
        return issues;
    }
    public static List<string> Incomplete(BoardRuleConfiguration c,int? sessionLimit,int? turnLimit,int maximumPlayers)
    {
        var issues=new List<string>();
        if(sessionLimit is null or <=0)issues.Add("Durée de session à définir dans Réglages du jeu.");
        if(turnLimit is null or <=0)issues.Add("Durée maximale du tour à définir dans Réglages du jeu.");
        var t=c.Turns;
        if(t.RollTimeoutSeconds is null)issues.Add("Délai de lancer du dé à définir.");
        if(t.JunctionTimeoutSeconds is null)issues.Add("Délai de choix d'embranchement à définir.");
        if(t.ChallengeTimeoutSeconds is null)issues.Add("Temps de réponse à définir.");
        if(t.InterceptionTimeoutSeconds is null)issues.Add("Temps d'interception à définir.");
        if(c.Inventory.ObjectPool.Count==0)issues.Add("Choisir un pool d'objets pour la distribution initiale et les bonus.");
        if(c.Economy.DefaultDifficulty is null)issues.Add("Difficulté de référence à définir (les épreuves peuvent la surcharger).");
        if(c.Duels.Source!="Bank"&&c.Duels.ChallengeIds.Count==0)issues.Add("Choisir des épreuves compatibles pour les duels.");
        if(c.RushFinale is {Enabled:true,AdvantageThresholdPoints:null})issues.Add("Seuil d'avantage de finale Rush à définir.");
        if(c.QuestProgress is {} q&&q.ArrivalRewardsByRank.Count!=maximumPlayers)
            issues.Add($"Définir les récompenses d'arrivée Quest pour les {maximumPlayers} rangs possibles.");
        return issues;
    }
}
