using AkibaQuiz.Api.Security;
using AkibaQuiz.Application.Interfaces;
using AkibaQuiz.Contracts.Models;
using Microsoft.AspNetCore.Mvc;

namespace AkibaQuiz.Api.Controllers;

[ApiController]
[Route("api/v2/admin/game-modes")]
[IgnoreAntiforgeryToken]
[TypeFilter(typeof(AdminApiKeyFilter))]
[TypeFilter(typeof(ApiExceptionFilter))]
public sealed class GameModesController(IGameService service) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> All(CancellationToken ct)
    {
        var modes = await service.GetModesAsync(ct);
        return Ok(modes.Select(m => new GameModeDto(m.Id, m.Name, m.Tag)).ToList());
    }
}
