using AkibaQuiz.Api.Security;
using AkibaQuiz.Application.Interfaces;
using AkibaQuiz.Application.Validation;
using AkibaQuiz.Contracts.Models.Boards;
using Microsoft.AspNetCore.Mvc;

namespace AkibaQuiz.Api.Controllers;

[ApiController]
[Route("api/v2/admin/board-mechanics")]
[IgnoreAntiforgeryToken]
[TypeFilter(typeof(AdminApiKeyFilter))]
[TypeFilter(typeof(ApiExceptionFilter))]
[ResponseCache(Duration=0,Location=ResponseCacheLocation.None,NoStore=true)]
public sealed class BoardMechanicsController(IBoardMechanicService mechanics):ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct,string? kind=null,string? mode=null,bool includeArchived=false)
        =>Ok(await mechanics.ListAsync(kind,mode,includeArchived,ct));
    [HttpGet("{code}")]
    public async Task<IActionResult> Get(string code,CancellationToken ct)
    {
        var item=await mechanics.GetAsync(code,ct);return item is null?NotFound():Ok(item);
    }
    [HttpGet("{code}/history")]
    public async Task<IActionResult> History(string code,CancellationToken ct)
    {
        if(await mechanics.GetAsync(code,ct) is null)return NotFound();
        return Ok(await mechanics.HistoryAsync(code,ct));
    }
    [HttpPut("{code}")]
    [RequestSizeLimit(BoardMechanicRules.MaxRequestBytes)]
    public async Task<IActionResult> Save(string code,[FromBody] SaveBoardMechanicRequest request,CancellationToken ct)
        =>Ok(await mechanics.SaveAsync(code,request,ct));
}
