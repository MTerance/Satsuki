using AkibaQuiz.Api.Security;
using AkibaQuiz.Application.Interfaces;
using AkibaQuiz.Application.Validation;
using AkibaQuiz.Contracts.Models.Boards;
using Microsoft.AspNetCore.Mvc;

namespace AkibaQuiz.Api.Controllers;

[ApiController]
[Route("api/v2/admin/board-layouts")]
[IgnoreAntiforgeryToken]
[TypeFilter(typeof(AdminApiKeyFilter))]
[TypeFilter(typeof(ApiExceptionFilter))]
[ResponseCache(Duration=0,Location=ResponseCacheLocation.None,NoStore=true)]
public sealed class BoardLayoutsController(IBoardLayoutService boards) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken ct,int page=1,int pageSize=25)
        =>Ok(await boards.SearchAsync(page,pageSize,ct));
    [HttpGet("{id:long}")]
    public async Task<IActionResult> Detail(long id,CancellationToken ct)
    {
        var result=await boards.GetAsync(id,ct);return result is null?NotFound():Ok(result);
    }
    [HttpPost]
    [RequestSizeLimit(BoardPlacement.MaxRequestBytes)]
    public async Task<IActionResult> Create([FromBody] CreateBoardLayoutRequest request,CancellationToken ct)
    {
        var result=await boards.CreateAsync(request,ct);
        return CreatedAtAction(nameof(Detail),new{id=result.Draft.Board.Id},result);
    }
    [HttpPut("{id:long}")]
    [RequestSizeLimit(BoardPlacement.MaxRequestBytes)]
    public async Task<IActionResult> Save(long id,[FromBody] SaveBoardLayoutRequest request,CancellationToken ct)
        =>Ok(await boards.SaveAsync(id,request,ct));
}
