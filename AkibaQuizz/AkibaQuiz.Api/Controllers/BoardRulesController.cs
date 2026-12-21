using AkibaQuiz.Api.Security;
using AkibaQuiz.Application.Interfaces;
using AkibaQuiz.Application.Validation;
using AkibaQuiz.Contracts.Models.Boards;
using Microsoft.AspNetCore.Mvc;

namespace AkibaQuiz.Api.Controllers;

[ApiController]
[Route("api/v2/admin/games/{id:long}/board-rules")]
[IgnoreAntiforgeryToken]
[TypeFilter(typeof(AdminApiKeyFilter))]
[TypeFilter(typeof(ApiExceptionFilter))]
[ResponseCache(Duration=0,Location=ResponseCacheLocation.None,NoStore=true)]
public sealed class BoardRulesController(IBoardRuleService rules):ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Get(long id,CancellationToken ct)
    {
        try{var editor=await rules.GetAsync(id,ct);return editor is null?NotFound():Ok(editor);}
        catch(KeyNotFoundException){return NotFound();}
    }
    [HttpPut]
    [RequestSizeLimit(BoardRuleValidator.MaxRequestBytes)]
    public async Task<IActionResult> Save(long id,[FromBody] SaveBoardRulesRequest request,CancellationToken ct)
    {
        try{return Ok(await rules.SaveAsync(id,request,ct));}
        catch(KeyNotFoundException){return NotFound();}
    }
}
