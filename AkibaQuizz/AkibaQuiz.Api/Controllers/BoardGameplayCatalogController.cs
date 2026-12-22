using System.Text.Json;
using System.Text.Json.Serialization;
using AkibaQuiz.Api.Security;
using AkibaQuiz.Application.Interfaces;
using AkibaQuiz.Application.Validation;
using AkibaQuiz.Contracts;
using AkibaQuiz.Contracts.Models.Boards;
using AkibaQuiz.Contracts.Models.Challenges;
using AkibaQuiz.Contracts.Requests;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using OrchardCore.Admin;

namespace AkibaQuiz.Api.Controllers;

[Authorize]
[ResponseCache(Duration=0,Location=ResponseCacheLocation.None,NoStore=true)]
public sealed class BoardGameplayCatalogController(IBoardGameplayService gameplay,
    IMultimodeGameService games,IBoardLayoutService boards,IAuthorizationService authorization,IQuickChallengeService quick,IQuestionCatalogService questions):Controller
{
    private static readonly JsonSerializerOptions Options=new(JsonSerializerDefaults.Web)
        {UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow};
    private async Task<bool> Allowed()=>await authorization.AuthorizeAsync(User,QuizPermissions.ViewQuizCatalog)
        &&await authorization.AuthorizeAsync(User,QuizPermissions.ManageQuizGames);
    [HttpGet]
    [Admin("AkibaQuizz/BoardGameplay","AkibaQuizzBoardGameplay")]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        if(!await Allowed())return Forbid();
        return View((await games.GetAllAsync(false,ct)).Where(g=>BoardGameplayRules.IsBoardMode(g.ModeTag)).ToList());
    }
    [HttpGet]
    [Admin("AkibaQuizz/BoardGameplay/Edit","AkibaQuizzBoardGameplayEdit")]
    public async Task<IActionResult> Edit(long id,CancellationToken ct)
    {
        if(!await Allowed())return Forbid();
        if(!ModelState.IsValid)return BadRequest();
        try {var result=await gameplay.GetAsync(id,null,ct);return result is null?NotFound():View(result);}
        catch(ApiValidationException ex){return BadRequest(ex.Message);}
        catch(ApiConflictException ex){return Conflict(ex.Message);}
    }
    [HttpGet]
    [Admin("AkibaQuizz/BoardGameplay/Data","AkibaQuizzBoardGameplayData")]
    public async Task<IActionResult> Data(long id,long? boardId,CancellationToken ct)
    {
        if(!await Allowed())return Forbid();
        if(!ModelState.IsValid)return BadRequest();
        try {var result=await gameplay.GetAsync(id,boardId,ct);return result is null?NotFound():new JsonResult(result,Options);}
        catch(ApiValidationException ex){return BadRequest(new{error=ex.Message});}
        catch(ApiConflictException ex){return Conflict(new{error=ex.Message});}
        catch(KeyNotFoundException){return NotFound(new{error="Plateau introuvable."});}
    }
    [HttpGet]
    [Admin("AkibaQuizz/BoardGameplay/Boards","AkibaQuizzBoardGameplayBoards")]
    public async Task<IActionResult> Boards(int page,CancellationToken ct)
    {
        if(!await Allowed())return Forbid();
        if(!ModelState.IsValid)return BadRequest();
        try{return new JsonResult(await boards.SearchAsync(page,50,ct),Options);}
        catch(ApiValidationException ex){return BadRequest(new{error=ex.Message});}
    }
    [HttpGet]
    [Admin("AkibaQuizz/BoardGameplay/Challenges","AkibaQuizzBoardGameplayChallenges")]
    public async Task<IActionResult> Challenges(long id,string? search,int page,CancellationToken ct)
    {
        if(!await Allowed())return Forbid();
        if(!ModelState.IsValid)return BadRequest();
        try{return new JsonResult(await gameplay.ChoicesAsync(id,search,page,ct),Options);}
        catch(ApiValidationException ex){return BadRequest(new{error=ex.Message});}
        catch(KeyNotFoundException){return NotFound();}
    }
    [HttpGet]
    [Admin("AkibaQuizz/BoardGameplay/Categories","AkibaQuizzBoardGameplayCategories")]
    public async Task<IActionResult> Categories(CancellationToken ct)
    {
        if(!await Allowed())return Forbid();
        return new JsonResult(await gameplay.CategoriesAsync(ct),Options);
    }
    [HttpGet]
    [Admin("AkibaQuizz/BoardGameplay/Questions","AkibaQuizzBoardGameplayQuestions")]
    public async Task<IActionResult> Questions([FromQuery] QuestionCatalogQuery query,CancellationToken ct)
    {
        if(!await Allowed())return Forbid();
        if(!ModelState.IsValid)return BadRequest();
        try{return new JsonResult(await questions.SearchAsync(query,ct),Options);}
        catch(ApiValidationException ex){return BadRequest(new{error=ex.Message});}
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(64*1024)]
    [RequestFormLimits(ValueLengthLimit=64*1024)]
    [Admin("AkibaQuizz/BoardGameplay/QuickCreate","AkibaQuizzBoardGameplayQuickCreate")]
    public async Task<IActionResult> QuickCreate(long id,[FromForm]string? payload,CancellationToken ct)
    {
        if(!await Allowed())return Forbid();
        if(!ModelState.IsValid||string.IsNullOrEmpty(payload))return BadRequest();
        try
        {
            var request=JsonSerializer.Deserialize<QuickChallengeRequest>(payload,Options);
            if(request is null)return BadRequest();
            return new JsonResult(await quick.CreateForGameAsync(id,request,ct),Options);
        }
        catch(JsonException){return BadRequest(new{error="Sélection JSON invalide."});}
        catch(ApiValidationException ex){return BadRequest(new{error=ex.Message});}
        catch(ApiConflictException ex){return Conflict(new{error=ex.Message});}
        catch(KeyNotFoundException){return NotFound();}
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(BoardGameplayRules.MaxRequestBytes)]
    [RequestFormLimits(ValueLengthLimit=BoardGameplayRules.MaxRequestBytes)]
    [Admin("AkibaQuizz/BoardGameplay/Save","AkibaQuizzBoardGameplaySave")]
    public async Task<IActionResult> Save(long id,[FromForm]string? payload,CancellationToken ct)
    {
        if(!await Allowed())return Forbid();
        if(!ModelState.IsValid||string.IsNullOrEmpty(payload))return BadRequest();
        try
        {
            var r=JsonSerializer.Deserialize<SaveBoardGameplayRequest>(payload,Options);
            if(r is null)return BadRequest();
            return new JsonResult(await gameplay.SaveAsync(id,r,ct),Options);
        }
        catch(JsonException){return BadRequest(new{error="JSON de brouillon invalide."});}
        catch(ApiValidationException ex){return BadRequest(new{error=ex.Message});}
        catch(ApiConflictException ex){return Conflict(new{error=ex.Message});}
        catch(KeyNotFoundException){return NotFound(new{error="Jeu ou plateau introuvable."});}
        catch(SqliteException ex) when(ex.SqliteErrorCode==19){return Conflict(new{error="Contrainte SQLite."});}
    }
}
