using AkibaQuiz.Api.Security;
using AkibaQuiz.Application.Interfaces;
using AkibaQuiz.Application.Validation;
using AkibaQuiz.Contracts.Models.Boards;
using Microsoft.AspNetCore.Mvc;

namespace AkibaQuiz.Api.Controllers;

[ApiController]
[Route("api/v2/admin/games/{id:long}/board-gameplay")]
[IgnoreAntiforgeryToken]
[TypeFilter(typeof(AdminApiKeyFilter))]
[TypeFilter(typeof(ApiExceptionFilter))]
[ResponseCache(Duration=0,Location=ResponseCacheLocation.None,NoStore=true)]
public sealed class BoardGameplayController(IBoardGameplayService gameplay):ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Get(long id,long? boardId,CancellationToken ct)
    {
        try { var result=await gameplay.GetAsync(id,boardId,ct);return result is null?NotFound():Ok(result); }
        catch(KeyNotFoundException){return NotFound();}
    }
    [HttpPut]
    [RequestSizeLimit(BoardGameplayRules.MaxRequestBytes)]
    public async Task<IActionResult> Save(long id,[FromBody] SaveBoardGameplayRequest request,CancellationToken ct)
    {
        try{return Ok(await gameplay.SaveAsync(id,request,ct));}
        catch(KeyNotFoundException){return NotFound();}
    }
    [HttpGet("challenges")]
    public async Task<IActionResult> Choices(long id,CancellationToken ct,string? search=null,int page=1)
    {
        try{return Ok(await gameplay.ChoicesAsync(id,search,page,ct));}
        catch(KeyNotFoundException){return NotFound();}
    }
}
