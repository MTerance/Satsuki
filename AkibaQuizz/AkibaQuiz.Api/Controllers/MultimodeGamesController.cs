using AkibaQuiz.Api.Mapping;
using AkibaQuiz.Api.Security;
using AkibaQuiz.Application.Interfaces;
using AkibaQuiz.Contracts.Dtos.Games;
using Microsoft.AspNetCore.Mvc;

namespace AkibaQuiz.Api.Controllers;

// Administration only. The Ciel catalogue still exposes its established Arcade contract.
[ApiController]
[Route("api/v2/admin/games")]
[IgnoreAntiforgeryToken]
[TypeFilter(typeof(AdminApiKeyFilter))]
[TypeFilter(typeof(ApiExceptionFilter))]
[ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class MultimodeGamesController(
    IMultimodeGameService service,
    IAuditActorProvider auditActorProvider) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> All([FromQuery] bool includeArchived = false, CancellationToken ct = default)
    {
        var items = await service.GetAllAsync(includeArchived, ct);
        return Ok(items.Select(MultimodeGameApiMapper.ToDto).ToList());
    }

    [HttpGet("{id:long}")]
    public async Task<IActionResult> Get(long id, CancellationToken ct)
    {
        if (id <= 0) return BadRequest(new { error = "Identifiant de jeu invalide." });
        var draft = await service.GetByIdAsync(id, ct);
        return draft is null ? NotFound() : Ok(MultimodeGameApiMapper.ToDto(draft));
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] SaveGameDraftDto input, CancellationToken ct)
    {
        var request = MultimodeGameApiMapper.ToRequest(input);
        // Never accept the author's identity from a request body.
        var actor = auditActorProvider.GetCurrent();
        var draft = await service.SaveAsync(null, request, actor.ActorId, ct);
        var dto = MultimodeGameApiMapper.ToDto(draft);
        return CreatedAtAction(nameof(Get), new { id = dto.Game.Id }, dto);
    }

    [HttpPut("{id:long}/draft")]
    public async Task<IActionResult> Update(long id, [FromBody] SaveGameDraftDto input, CancellationToken ct)
    {
        if (id <= 0) return BadRequest(new { error = "Identifiant de jeu invalide." });
        var request = MultimodeGameApiMapper.ToRequest(input);
        var actor = auditActorProvider.GetCurrent();
        try
        {
            var draft = await service.SaveAsync(id, request, actor.ActorId, ct);
            // Return the new revision expected on the next PUT.
            return Ok(MultimodeGameApiMapper.ToDto(draft));
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
        }
    }
}
