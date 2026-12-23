using System.Text.Json;
using System.Text.Json.Serialization;
using AkibaQuiz.Api.Security;
using AkibaQuiz.Application.Interfaces;
using AkibaQuiz.Application.Validation;
using AkibaQuiz.Contracts;
using AkibaQuiz.Contracts.Models.Boards;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using OrchardCore.Admin;

namespace AkibaQuiz.Api.Controllers;

[Authorize]
[ResponseCache(Duration=0,Location=ResponseCacheLocation.None,NoStore=true)]
public sealed class BoardRuleCatalogController(IBoardRuleService rules,
    IAuthorizationService authorization):Controller
{
    private static readonly JsonSerializerOptions Options=new(JsonSerializerDefaults.Web)
        {UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow};
    private async Task<bool> Allowed()=>await authorization.AuthorizeAsync(User,QuizPermissions.ViewQuizCatalog)
        &&await authorization.AuthorizeAsync(User,QuizPermissions.ManageQuizGames);
    [HttpGet]
    [Admin("AkibaQuizz/BoardRules","AkibaQuizzBoardRules")]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        if(!await Allowed())return Forbid();
        return RedirectToAction("Index","GameCatalog",new{area="AkibaQuiz.Api"});
    }
    [HttpGet]
    [Admin("AkibaQuizz/BoardRules/Edit","AkibaQuizzBoardRulesEdit")]
    public async Task<IActionResult> Edit(long id,CancellationToken ct,bool panel=false)
    {
        if(!await Allowed())return Forbid();
        if(!ModelState.IsValid)return BadRequest();
        try{var editor=await rules.GetAsync(id,ct);if(editor is null)return NotFound();
            return panel?PartialView("_StudioRules",editor):RedirectToAction("Edit","BoardGameplayCatalog",new{area="AkibaQuiz.Api",id,section="rules"});}
        catch(ApiValidationException ex){return BadRequest(ex.Message);}
        catch(ApiConflictException ex){return Conflict(ex.Message);}
        catch(KeyNotFoundException){return NotFound();}
    }
    [HttpGet]
    [Admin("AkibaQuizz/BoardRules/Data","AkibaQuizzBoardRulesData")]
    public async Task<IActionResult> Data(long id,CancellationToken ct)
    {
        if(!await Allowed())return Forbid();
        if(!ModelState.IsValid)return BadRequest();
        try{var editor=await rules.GetAsync(id,ct);return editor is null?NotFound():new JsonResult(editor,Options);}
        catch(ApiValidationException ex){return BadRequest(new{error=ex.Message});}
        catch(ApiConflictException ex){return Conflict(new{error=ex.Message});}
        catch(KeyNotFoundException){return NotFound();}
    }
    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(BoardRuleValidator.MaxRequestBytes)]
    [RequestFormLimits(ValueLengthLimit=BoardRuleValidator.MaxRequestBytes)]
    [Admin("AkibaQuizz/BoardRules/Save","AkibaQuizzBoardRulesSave")]
    public async Task<IActionResult> Save(long id,[FromForm]string? payload,CancellationToken ct)
    {
        if(!await Allowed())return Forbid();
        if(!ModelState.IsValid||string.IsNullOrEmpty(payload))return BadRequest();
        try
        {
            var r=JsonSerializer.Deserialize<SaveBoardRulesRequest>(payload,Options);
            if(r is null)return BadRequest();
            return new JsonResult(await rules.SaveAsync(id,r,ct),Options);
        }
        catch(JsonException){return BadRequest(new{error="JSON de règles invalide."});}
        catch(ApiValidationException ex){return BadRequest(new{error=ex.Message});}
        catch(ApiConflictException ex){return Conflict(new{error=ex.Message});}
        catch(KeyNotFoundException){return NotFound();}
        catch(SqliteException ex) when(ex.SqliteErrorCode==19){return Conflict(new{error="Contrainte SQLite."});}
    }
}
