using AkibaQuiz.Api.Security;
using AkibaQuiz.Application.Interfaces;
using Microsoft.AspNetCore.Mvc;

namespace AkibaQuiz.Api.Controllers;

[ApiController]
[Route("api/v2/admin/stages")]
[IgnoreAntiforgeryToken]
[TypeFilter(typeof(AdminApiKeyFilter))]
[TypeFilter(typeof(ApiExceptionFilter))]
[ResponseCache(Duration=0,Location=ResponseCacheLocation.None,NoStore=true)]
public sealed class StageGeometriesController(IStageGeometryService geometry) : ControllerBase
{
    [HttpGet("captures/{id:long}/geometries")]
    public async Task<IActionResult> History(long id,CancellationToken ct,int page=1,int pageSize=25)
    {
        if(id<=0)return BadRequest(new{error="Identifiant invalide."});
        var result=await geometry.HistoryAsync(id,page,pageSize,ct);
        return result is null?NotFound():Ok(result);
    }
    [HttpGet("geometries/{id:long}")]
    public async Task<IActionResult> Detail(long id,CancellationToken ct)
    {
        if(id<=0)return BadRequest(new{error="Identifiant invalide."});
        var result=await geometry.GetAsync(id,ct);
        return result is null?NotFound():Ok(result);
    }
    [HttpGet("geometries/{id:long}/package")]
    public async Task<IActionResult> Package(long id,CancellationToken ct)
    {
        if(id<=0)return BadRequest(new{error="Identifiant invalide."});
        var result=await geometry.ExportAsync(id,ct);
        return result is null?NotFound():File(result,"application/zip",$"stage-geometry-{id}.zip");
    }
}
