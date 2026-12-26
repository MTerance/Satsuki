using AkibaQuiz.Api.Security;
using AkibaQuiz.Application.Interfaces;
using AkibaQuiz.Contracts.Requests;
using Microsoft.AspNetCore.Mvc;

namespace AkibaQuiz.Api.Controllers;

[ApiController]
[Route("api/v2/admin/challenges")]
[IgnoreAntiforgeryToken]
[TypeFilter(typeof(AdminApiKeyFilter))]
[TypeFilter(typeof(ApiExceptionFilter))]
[ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class ChallengesController(IChallengeService service) : ControllerBase
{
    [HttpGet("types")]
    public async Task<IActionResult> Types(CancellationToken ct)
        => Ok(await service.GetTypesAsync(ct));

    [HttpGet]
    public async Task<IActionResult> All([FromQuery] ChallengeSearchQuery query, CancellationToken ct)
        => Ok(await service.SearchAsync(query, ct));

    [HttpGet("{id:long}")]
    public async Task<IActionResult> Get(long id, CancellationToken ct)
    {
        if (id <= 0) return BadRequest(new { error = "Identifiant d'épreuve invalide." });
        var result = await service.GetByIdAsync(id, ct);
        return result is null ? NotFound() : Ok(result);
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] SaveChallengeRequest input, CancellationToken ct)
    {
        var result = await service.SaveAsync(null, input, ct);
        return CreatedAtAction(nameof(Get), new { id = result.Challenge.Id }, result);
    }

    [HttpPut("{id:long}/draft")]
    public async Task<IActionResult> Update(long id, [FromBody] SaveChallengeRequest input, CancellationToken ct)
    {
        if (id <= 0) return BadRequest(new { error = "Identifiant d'épreuve invalide." });
        try
        {
            return Ok(await service.SaveAsync(id, input, ct));
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
        }
    }
}
