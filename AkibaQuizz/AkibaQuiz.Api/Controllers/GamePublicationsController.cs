using AkibaQuiz.Api.Security;
using AkibaQuiz.Application.Interfaces;
using AkibaQuiz.Contracts.Models.Publications;
using Microsoft.AspNetCore.Mvc;

namespace AkibaQuiz.Api.Controllers;

[ApiController]
[Route("api/v2/admin/games/{id:long}/publication")]
[IgnoreAntiforgeryToken]
[TypeFilter(typeof(AdminApiKeyFilter))]
[TypeFilter(typeof(ApiExceptionFilter))]
[ResponseCache(Duration=0,Location=ResponseCacheLocation.None,NoStore=true)]
public sealed class GamePublicationAdminController(IGamePublicationService publications):ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Validate(long id,CancellationToken ct)
    {
        var result=await publications.ValidateAsync(id,ct);
        return result is null?NotFound():Ok(result);
    }

    [HttpPost]
    [RequestSizeLimit(4096)]
    public async Task<IActionResult> Publish(long id,[FromBody]PublishGameRequest request,CancellationToken ct)
    {
        try
        {
            var result=await publications.PublishAsync(id,request,ct);
            return StatusCode(result.Created?201:200,result);
        }
        catch(KeyNotFoundException){return NotFound();}
    }
}

[ApiController]
[Route("api/v2/catalog/publications")]
[IgnoreAntiforgeryToken]
[TypeFilter(typeof(CielCatalogApiKeyFilter))]
[TypeFilter(typeof(ApiExceptionFilter))]
[ResponseCache(Duration=0,Location=ResponseCacheLocation.None,NoStore=true)]
public sealed class GamePublicationsController(IGamePublicationService publications):ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List([FromQuery]long? gameId=null,[FromQuery]int page=1,
        [FromQuery]int pageSize=50,[FromQuery]bool latestOnly=true,CancellationToken ct=default)
        =>Ok(await publications.ListAsync(gameId,page,pageSize,latestOnly,ct));

    [HttpGet("{gameId:long}/{version:long}/snapshot")]
    public async Task<IActionResult> Snapshot(long gameId,long version,CancellationToken ct)
    {
        var file=await publications.SnapshotAsync(gameId,version,ct);
        if(file is null)return NotFound();
        Response.Headers["X-Akiba-SHA256"]=file.Info.SnapshotSha256;
        return File(file.Bytes,"application/json",$"game-{gameId}-v{version}.json");
    }

    [HttpGet("{gameId:long}/{version:long}/assets/{key}")]
    public async Task<IActionResult> Asset(long gameId,long version,string key,CancellationToken ct)
    {
        var file=await publications.AssetAsync(gameId,version,key,ct);
        if(file is null)return NotFound();
        Response.Headers["X-Akiba-SHA256"]=file.Sha256;
        return File(file.Bytes,"application/octet-stream",file.Key);
    }
}
