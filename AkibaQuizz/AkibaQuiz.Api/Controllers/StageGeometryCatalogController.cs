using AkibaQuiz.Api.Security;
using AkibaQuiz.Application.Interfaces;
using AkibaQuiz.Contracts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OrchardCore.Admin;

namespace AkibaQuiz.Api.Controllers;

[Authorize]
[ResponseCache(Duration=0,Location=ResponseCacheLocation.None,NoStore=true)]
public sealed class StageGeometryCatalogController(IStageGeometryService geometry,IAuthorizationService authorization) : Controller
{
    private Task<bool> CanViewAsync()=>authorization.AuthorizeAsync(User,QuizPermissions.ViewQuizCatalog);

    [HttpGet]
    [Admin("AkibaQuizz/StageGeometry/History","AkibaQuizzStageGeometryHistory")]
    public async Task<IActionResult> History(long id,CancellationToken ct,int page=1,int pageSize=25)
    {
        if(!await CanViewAsync())return Forbid();
        if(!ModelState.IsValid||id<=0)return BadRequest("Identifiant ou pagination invalide.");
        try
        {
            var result=await geometry.HistoryAsync(id,page,pageSize,ct);
            ViewData["CanManage"]=await authorization.AuthorizeAsync(User,QuizPermissions.ManageQuizGames);
            return result is null?NotFound():View(result);
        }
        catch(ApiValidationException ex){return BadRequest(ex.Message);}
    }
    [HttpGet]
    [Admin("AkibaQuizz/StageGeometry/Detail","AkibaQuizzStageGeometryDetail")]
    public async Task<IActionResult> Detail(long id,CancellationToken ct)
    {
        if(!await CanViewAsync())return Forbid();
        if(!ModelState.IsValid||id<=0)return BadRequest("Identifiant invalide.");
        var result=await geometry.GetAsync(id,ct);
        return result is null?NotFound():View(result);
    }
    [HttpGet]
    [Admin("AkibaQuizz/StageGeometry/Package","AkibaQuizzStageGeometryPackage")]
    public async Task<IActionResult> Package(long id,CancellationToken ct)
    {
        if(!await CanViewAsync())return Forbid();
        if(!ModelState.IsValid||id<=0)return BadRequest("Identifiant invalide.");
        try
        {
            var result=await geometry.ExportAsync(id,ct);
            return result is null?NotFound():File(result,"application/zip",$"stage-geometry-{id}.zip");
        }
        catch(ApiConflictException ex){return Conflict(ex.Message);}
    }
}
