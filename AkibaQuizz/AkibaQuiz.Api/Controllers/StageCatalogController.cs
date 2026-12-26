using AkibaQuiz.Api.Admin.Stages;
using AkibaQuiz.Api.Security;
using AkibaQuiz.Application.Interfaces;
using AkibaQuiz.Application.Validation;
using AkibaQuiz.Contracts;
using AkibaQuiz.Contracts.Models.Stages;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using OrchardCore.Admin;

namespace AkibaQuiz.Api.Controllers;

[Authorize]
[ResponseCache(Duration=0,Location=ResponseCacheLocation.None,NoStore=true)]
public sealed class StageCatalogController(IStageService stages,IAuthorizationService authorization) : Controller
{
    private Task<bool> CanViewAsync()=>authorization.AuthorizeAsync(User,QuizPermissions.ViewQuizCatalog);
    private Task<bool> CanManageAsync()=>authorization.AuthorizeAsync(User,QuizPermissions.ManageQuizGames);

    [HttpGet]
    [Admin("AkibaQuizz/Stages","AkibaQuizzStageCatalog")]
    public async Task<IActionResult> Index([FromQuery] StageSearchQuery query,CancellationToken ct)
    {
        if (!await CanViewAsync()) return Forbid();
        if (!ModelState.IsValid) return BadRequest(ModelState);
        try
        {
            var page=await stages.SearchAsync(query,ct);
            return View(new StageCatalogVm(query,page,await CanManageAsync(),
                await authorization.AuthorizeAsync(User,QuizPermissions.ViewQuizAudit)));
        }
        catch (ApiValidationException ex) { return BadRequest(ex.Message); }
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(StagePackageReader.MaxRequestBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit=StagePackageReader.MaxRequestBytes)]
    [Admin("AkibaQuizz/Stages/Import","AkibaQuizzStageImport")]
    public async Task<IActionResult> Import([FromForm(Name="package")] IFormFile? package,CancellationToken ct)
    {
        if (!await CanViewAsync() || !await CanManageAsync()) return Forbid();
        if (package is null || package.Length<=0 || package.Length>StagePackageReader.MaxArchiveBytes)
            ModelState.AddModelError("","Sélectionner un ZIP Stage Studio de 22 Mio maximum.");
        if (ModelState.IsValid)
        {
            try
            {
                await using var stream=package!.OpenReadStream();
                var result=await stages.ImportAsync(stream,ct);
                if(result.Geometry is not null)
                    return RedirectToAction("Detail","StageGeometryCatalog",new {area="AkibaQuiz.Api",id=result.Geometry.Geometry.Id});
                return RedirectToAction(nameof(Detail),new {area="AkibaQuiz.Api",id=result.Detail.Capture.Id});
            }
            catch (ApiValidationException ex) { ModelState.AddModelError("",ex.Message); }
            catch (ApiConflictException ex) { ModelState.AddModelError("",ex.Message); Response.StatusCode=409; }
        }
        var query=new StageSearchQuery();
        if (Response.StatusCode!=409) Response.StatusCode=400;
        return View("Index",new StageCatalogVm(query,await stages.SearchAsync(query,ct),true,
            await authorization.AuthorizeAsync(User,QuizPermissions.ViewQuizAudit)));
    }

    [HttpGet]
    [Admin("AkibaQuizz/Stages/History","AkibaQuizzStageHistory")]
    public async Task<IActionResult> History(long id,CancellationToken ct,int page=1,int pageSize=25)
    {
        if (!await CanViewAsync()) return Forbid();
        if (!ModelState.IsValid || id<=0) return BadRequest("Identifiant ou pagination invalide.");
        try
        {
            var data=await stages.HistoryAsync(id,page,pageSize,ct);
            ViewData["CanManage"]=await CanManageAsync();
            return data is null?NotFound():View(data);
        }
        catch (ApiValidationException ex) { return BadRequest(ex.Message); }
    }

    [HttpGet]
    [Admin("AkibaQuizz/Stages/Detail","AkibaQuizzStageDetail")]
    public async Task<IActionResult> Detail(long id,CancellationToken ct)
    {
        if (!await CanViewAsync()) return Forbid();
        if (!ModelState.IsValid || id<=0) return BadRequest("Identifiant invalide.");
        var data=await stages.GetCaptureAsync(id,ct);
        ViewData["CanManage"]=await CanManageAsync();
        return data is null?NotFound():View(data);
    }

    [HttpGet]
    [Admin("AkibaQuizz/Stages/Map","AkibaQuizzStageMap")]
    public async Task<IActionResult> Map(long id,CancellationToken ct)
    {
        if (!await CanViewAsync()) return Forbid();
        if (!ModelState.IsValid || id<=0) return BadRequest("Identifiant invalide.");
        try
        {
            var data=await stages.GetFileAsync(id,ct);
            if (data is null) return NotFound();
            Response.Headers["X-Content-Type-Options"]="nosniff";
            return File(data.Png,"image/png");
        }
        catch (ApiConflictException ex) { return Conflict(ex.Message); }
    }

    [HttpGet]
    [Admin("AkibaQuizz/Stages/Package","AkibaQuizzStagePackage")]
    public async Task<IActionResult> Package(long id,CancellationToken ct)
    {
        if (!await CanViewAsync()) return Forbid();
        if (!ModelState.IsValid || id<=0) return BadRequest("Identifiant invalide.");
        try
        {
            var data=await stages.ExportAsync(id,ct);
            return data is null?NotFound():File(data,"application/zip",$"stage-capture-{id}.zip");
        }
        catch (ApiConflictException ex) { return Conflict(ex.Message); }
    }
}
