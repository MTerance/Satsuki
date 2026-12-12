using AkibaQuiz.Api.Mapping;
using AkibaQuiz.Api.Security;
using AkibaQuiz.Application.Interfaces;
using Microsoft.AspNetCore.Mvc;

namespace AkibaQuiz.Api.Controllers;

[ApiController]
[Route("api/catalog/games")]
[TypeFilter(typeof(CielCatalogApiKeyFilter))]
[TypeFilter(typeof(ApiExceptionFilter))]
public sealed class GameFullController(
    IGameService service)
    : ControllerBase
{
    #region Catalogue

    [HttpGet]
    public async Task<IActionResult> All(
        CancellationToken ct)
    {
        var summaries = await service.GetSummariesAsync(ct);

        return Ok(
            summaries
                .Select(QuizApiMapper.ToDto)
                .ToList());
    }

    #endregion

    #region Chargement complet

    [HttpGet("{id:long:min(1)}")]
    public async Task<IActionResult> Get(
        long id,
        CancellationToken ct)
    {
        var full = await service.GetFullAsync(id, ct);

        return full is null
            ? NotFound()
            : Ok(QuizApiMapper.ToDto(full));
    }

    #endregion
}