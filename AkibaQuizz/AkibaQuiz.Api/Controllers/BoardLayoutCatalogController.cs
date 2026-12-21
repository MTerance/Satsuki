using System.Text.Json;
using System.Text.Json.Serialization;
using AkibaQuiz.Api.Security;
using AkibaQuiz.Api.Admin.Boards;
using AkibaQuiz.Contracts.Models.Stages;
using AkibaQuiz.Application.Interfaces;
using AkibaQuiz.Application.Validation;
using AkibaQuiz.Contracts;
using AkibaQuiz.Contracts.Models.Boards;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using OrchardCore.Admin;

namespace AkibaQuiz.Api.Controllers;

// Session-authenticated Orchard endpoints. Never expose the Admin API key to the browser.
[Authorize]
[ResponseCache(Duration=0,Location=ResponseCacheLocation.None,NoStore=true)]
public sealed class BoardLayoutCatalogController(IBoardLayoutService boards,IStageGeometryService geometry,
    IAuthorizationService authorization) : Controller
{
    private static readonly JsonSerializerOptions JsonOptions=new(JsonSerializerDefaults.Web)
    {UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow};
    private Task<bool> CanView()=>authorization.AuthorizeAsync(User,QuizPermissions.ViewQuizCatalog);
    private Task<bool> CanEdit()=>authorization.AuthorizeAsync(User,QuizPermissions.ManageQuizGames);

    [HttpGet]
    [Admin("AkibaQuizz/BoardLayouts","AkibaQuizzBoardLayouts")]
    public async Task<IActionResult> Index(CancellationToken ct,int page=1,int pageSize=25)
    {
        if(!await CanView())return Forbid();
        if(!ModelState.IsValid)return BadRequest();
        try
        {
            ViewData["CanEdit"]=await CanEdit();
            return View(await boards.SearchAsync(page,pageSize,ct));
        }
        catch(ApiValidationException ex){return BadRequest(ex.Message);}
    }
    // A read-only wizard: choose a stage, a capture, then an immutable geometry revision.
    // No implicit selection of the latest geometry and no creation until CreateSave.
    [HttpGet]
    [Admin("AkibaQuizz/BoardLayouts/New","AkibaQuizzBoardLayoutNew")]
    public async Task<IActionResult> New(CancellationToken ct,[FromServices] IStageService stages,
        long? stageId=null,long? captureId=null,string? text=null,int page=1,int pageSize=25)
    {
        if(!await CanView()||!await CanEdit())return Forbid();
        if(!ModelState.IsValid||(stageId.HasValue&&stageId.Value<=0)||
            (captureId.HasValue&&captureId.Value<=0)||page<1||pageSize<1||pageSize>100)
            return BadRequest("Sélection ou pagination invalide.");
        try
        {
            if(captureId.HasValue)
            {
                var capture=await stages.GetCaptureAsync(captureId.Value,ct);
                if(capture is null)return NotFound();
                if(stageId.HasValue&&capture.Capture.IdStage!=stageId.Value)
                    return BadRequest("Cette capture n'appartient pas au décor sélectionné.");
                var revisions=await geometry.HistoryAsync(captureId.Value,page,pageSize,ct);
                if(revisions is null)return NotFound();
                return View(new BoardLayoutCreationVm{Capture=capture.Capture,Geometries=revisions});
            }
            if(stageId.HasValue)
            {
                var captures=await stages.HistoryAsync(stageId.Value,page,pageSize,ct);
                return captures is null?NotFound():View(new BoardLayoutCreationVm{Captures=captures});
            }
            var results=await stages.SearchAsync(new StageSearchQuery{Text=text,Page=page,PageSize=pageSize},ct);
            return View(new BoardLayoutCreationVm{Stages=results,Text=text});
        }
        catch(ApiValidationException ex){return BadRequest(ex.Message);}
    }
    [HttpGet]
    [Admin("AkibaQuizz/BoardLayouts/Create","AkibaQuizzBoardLayoutCreate")]
    public async Task<IActionResult> Create(long id,CancellationToken ct)
    {
        if(!await CanView()||!await CanEdit())return Forbid();
        if(!ModelState.IsValid||id<=0)return BadRequest("Géométrie invalide.");
        var g=await geometry.GetAsync(id,ct);return g is null?NotFound():View(g);
    }
    [HttpPost]
    [ValidateAntiForgeryToken]
    [Admin("AkibaQuizz/BoardLayouts/CreateSave","AkibaQuizzBoardLayoutCreateSave")]
    public async Task<IActionResult> CreateSave(long idGeometry,string? name,CancellationToken ct)
    {
        if(!await CanView()||!await CanEdit())return Forbid();
        if(!ModelState.IsValid)return BadRequest();
        try
        {
            var result=await boards.CreateAsync(new(){IdGeometry=idGeometry,Name=name??""},ct);
            return RedirectToAction(nameof(Edit),new{area="AkibaQuiz.Api",id=result.Draft.Board.Id});
        }
        catch(ApiValidationException ex){return BadRequest(ex.Message);}
        catch(KeyNotFoundException){return NotFound();}
        catch(ApiConflictException ex){return Conflict(ex.Message);}
        catch(SqliteException ex) when(ex.SqliteErrorCode==19){return Conflict("Contrainte SQLite.");}
    }
    [HttpGet]
    [Admin("AkibaQuizz/BoardLayouts/Edit","AkibaQuizzBoardLayoutEdit")]
    public async Task<IActionResult> Edit(long id,CancellationToken ct)
    {
        if(!await CanView())return Forbid();
        if(!ModelState.IsValid||id<=0)return BadRequest();
        var result=await boards.GetAsync(id,ct);
        if(result is null)return NotFound();
        ViewData["CanEdit"]=await CanEdit();
        return View(result);
    }
    [HttpGet]
    [Admin("AkibaQuizz/BoardLayouts/Data","AkibaQuizzBoardLayoutData")]
    public async Task<IActionResult> Data(long id,CancellationToken ct)
    {
        if(!await CanView())return Forbid();
        if(!ModelState.IsValid||id<=0)return BadRequest();
        var result=await boards.GetAsync(id,ct);
        return result is null?NotFound():new JsonResult(result,JsonOptions);
    }
    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(BoardPlacement.MaxRequestBytes)]
    [RequestFormLimits(ValueLengthLimit=BoardPlacement.MaxRequestBytes)]
    [Admin("AkibaQuizz/BoardLayouts/Save","AkibaQuizzBoardLayoutSave")]
    public async Task<IActionResult> Save(long id,[FromForm] string? payload,CancellationToken ct)
    {
        if(!await CanView()||!await CanEdit())return Forbid();
        if(!ModelState.IsValid||id<=0||string.IsNullOrEmpty(payload))return BadRequest(new{error="Requête invalide."});
        try
        {
            var request=JsonSerializer.Deserialize<SaveBoardLayoutRequest>(payload,JsonOptions);
            if(request is null)return BadRequest(new{error="Brouillon absent."});
            var result=await boards.SaveAsync(id,request,ct);
            return new JsonResult(result,JsonOptions);
        }
        catch(JsonException){return BadRequest(new{error="JSON de brouillon invalide."});}
        catch(ApiValidationException ex){return BadRequest(new{error=ex.Message});}
        catch(ApiConflictException ex){return Conflict(new{error=ex.Message});}
        catch(KeyNotFoundException){return NotFound(new{error="Plateau introuvable."});}
        catch(SqliteException ex) when(ex.SqliteErrorCode==19){return Conflict(new{error="Contrainte SQLite."});}
    }
}
