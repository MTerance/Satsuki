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
public sealed class BoardMechanicCatalogController(IBoardMechanicService mechanics,IAuthorizationService authorization):Controller
{
    private static readonly JsonSerializerOptions Options=new(JsonSerializerDefaults.Web)
        {UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow};
    private async Task<bool> Allowed()=>await authorization.AuthorizeAsync(User,QuizPermissions.ViewQuizCatalog)
        &&await authorization.AuthorizeAsync(User,QuizPermissions.ManageQuizGames);
    [HttpGet]
    [Admin("AkibaQuizz/BoardMechanics","AkibaQuizzBoardMechanics")]
    public async Task<IActionResult> Index()
    {if(!await Allowed())return Forbid();return View();}
    [HttpGet]
    [Admin("AkibaQuizz/BoardMechanics/Data","AkibaQuizzBoardMechanicsData")]
    public async Task<IActionResult> Data(CancellationToken ct)
    {
        if(!await Allowed())return Forbid();
        try{return new JsonResult(await mechanics.ListAsync(null,null,true,ct),Options);}
        catch(ApiConflictException ex){return Conflict(new{error=ex.Message});}
    }
    [HttpGet]
    [Admin("AkibaQuizz/BoardMechanics/History","AkibaQuizzBoardMechanicsHistory")]
    public async Task<IActionResult> History(string code,CancellationToken ct)
    {
        if(!await Allowed())return Forbid();
        if(!ModelState.IsValid)return BadRequest();
        try
        {
            if(await mechanics.GetAsync(code,ct) is null)return NotFound();
            return new JsonResult(await mechanics.HistoryAsync(code,ct),Options);
        }
        catch(ApiValidationException ex){return BadRequest(new{error=ex.Message});}
        catch(ApiConflictException ex){return Conflict(new{error=ex.Message});}
    }
    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(BoardMechanicRules.MaxRequestBytes)]
    [RequestFormLimits(ValueLengthLimit=BoardMechanicRules.MaxRequestBytes)]
    [Admin("AkibaQuizz/BoardMechanics/Save","AkibaQuizzBoardMechanicsSave")]
    public async Task<IActionResult> Save(string code,[FromForm]string? payload,CancellationToken ct)
    {
        if(!await Allowed())return Forbid();
        if(!ModelState.IsValid||string.IsNullOrEmpty(payload))return BadRequest();
        try
        {
            var r=JsonSerializer.Deserialize<SaveBoardMechanicRequest>(payload,Options);
            if(r is null)return BadRequest();
            return new JsonResult(await mechanics.SaveAsync(code,r,ct),Options);
        }
        catch(JsonException){return BadRequest(new{error="JSON de mécanique invalide."});}
        catch(ApiValidationException ex){return BadRequest(new{error=ex.Message});}
        catch(ApiConflictException ex){return Conflict(new{error=ex.Message});}
        catch(SqliteException ex) when(ex.SqliteErrorCode==19){return Conflict(new{error="Contrainte SQLite."});}
    }
}
