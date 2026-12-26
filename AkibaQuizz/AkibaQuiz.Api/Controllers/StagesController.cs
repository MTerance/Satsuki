using AkibaQuiz.Api.Security;
using AkibaQuiz.Application.Interfaces;
using AkibaQuiz.Application.Validation;
using AkibaQuiz.Contracts.Models.Stages;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace AkibaQuiz.Api.Controllers;

[ApiController]
[Route("api/v2/admin/stages")]
[IgnoreAntiforgeryToken]
[TypeFilter(typeof(AdminApiKeyFilter))]
[TypeFilter(typeof(ApiExceptionFilter))]
[ResponseCache(Duration=0,Location=ResponseCacheLocation.None,NoStore=true)]
public sealed class StagesController(IStageService stages) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> All([FromQuery] StageSearchQuery query,CancellationToken ct)
        => Ok(await stages.SearchAsync(query,ct));

    [HttpGet("{stageId:long}/captures")]
    public async Task<IActionResult> History(long stageId,CancellationToken ct,int page=1,int pageSize=25)
    {
        if (stageId<=0) return BadRequest(new {error="Identifiant invalide."});
        var result=await stages.HistoryAsync(stageId,page,pageSize,ct);
        return result is null ? NotFound() : Ok(result);
    }

    [HttpGet("captures/{id:long}")]
    public async Task<IActionResult> Capture(long id,CancellationToken ct)
    {
        if (id<=0) return BadRequest(new {error="Identifiant invalide."});
        var result=await stages.GetCaptureAsync(id,ct);
        return result is null ? NotFound() : Ok(result);
    }

    [HttpGet("captures/{id:long}/map")]
    public async Task<IActionResult> Map(long id,CancellationToken ct)
    {
        if (id<=0) return BadRequest(new {error="Identifiant invalide."});
        var file=await stages.GetFileAsync(id,ct);
        if (file is null) return NotFound();
        Response.Headers["X-Content-Type-Options"]="nosniff";
        return File(file.Png,"image/png");
    }

    [HttpGet("captures/{id:long}/package")]
    public async Task<IActionResult> Package(long id,CancellationToken ct)
    {
        if (id<=0) return BadRequest(new {error="Identifiant invalide."});
        var archive=await stages.ExportAsync(id,ct);
        return archive is null ? NotFound() : File(archive,"application/zip",$"stage-capture-{id}.zip");
    }

    [HttpPost("import")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(StagePackageReader.MaxRequestBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit=StagePackageReader.MaxRequestBytes)]
    public async Task<IActionResult> Import([FromForm(Name="package")] IFormFile? package,CancellationToken ct)
    {
        if (package is null || package.Length<=0 || package.Length>StagePackageReader.MaxArchiveBytes)
            return BadRequest(new {error="Un package ZIP SSS est requis (22 Mio maximum)."});
        await using var stream=package.OpenReadStream();
        var result=await stages.ImportAsync(stream,ct);
        if (!result.Created) return Ok(result);
        if (result.Geometry is not null)
            return CreatedAtAction(nameof(StageGeometriesController.Detail),"StageGeometries",
                new {id=result.Geometry.Geometry.Id},result);
        return CreatedAtAction(nameof(Capture),new {id=result.Detail.Capture.Id},result);
    }
}
