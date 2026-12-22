using AkibaQuiz.Api.Security;
using AkibaQuiz.Application.Interfaces;
using AkibaQuiz.Contracts;
using AkibaQuiz.Contracts.Models.Publications;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OrchardCore.Admin;

namespace AkibaQuiz.Api.Controllers;

[Authorize]
[ResponseCache(Duration=0,Location=ResponseCacheLocation.None,NoStore=true)]
public sealed class GamePublicationCatalogController(IGamePublicationService publications,IMultimodeGameService games,
    IAuthorizationService authorization):Controller
{
    private async Task<bool> Allowed()=>await authorization.AuthorizeAsync(User,QuizPermissions.ViewQuizCatalog)
        &&await authorization.AuthorizeAsync(User,QuizPermissions.ManageQuizGames);

    [HttpGet]
    [Admin("AkibaQuizz/Publications","AkibaQuizzPublications")]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        if(!await Allowed())return Forbid();
        return View((await games.GetAllAsync(false,ct)).ToList());
    }

    [HttpGet]
    [Admin("AkibaQuizz/Publications/Review","AkibaQuizzPublicationReview")]
    public async Task<IActionResult> Review(long id,CancellationToken ct)
    {
        if(!await Allowed())return Forbid();
        if(id<=0||!ModelState.IsValid)return BadRequest();
        try{return await ReviewCore(id,ct);}
        catch(ApiValidationException e){return BadRequest(e.Message);}
        catch(ApiConflictException e){return Conflict(e.Message);}
    }
    private async Task<IActionResult> ReviewCore(long id,CancellationToken ct)
    {
        var report=await publications.ValidateAsync(id,ct);
        if(report is null)return NotFound();
        ViewData["History"]=(await publications.ListAsync(id,1,100,false,ct)).Items;
        return View("Review",report);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(16384)]
    [Admin("AkibaQuizz/Publications/Publish","AkibaQuizzPublicationPublish")]
    public async Task<IActionResult> Publish(long id,[FromForm]string expectedFingerprint,[FromForm]bool confirm,CancellationToken ct)
    {
        if(!await Allowed())return Forbid();
        if(id<=0||!confirm||!ModelState.IsValid)return BadRequest("Confirmation et empreinte requises.");
        try
        {
            var result=await publications.PublishAsync(id,new PublishGameRequest{ExpectedFingerprint=expectedFingerprint},ct);
            TempData["PublicationMessage"]=result.Created
                ?$"Version {result.Publication.Version} publiée."
                :$"Version {result.Publication.Version} déjà publiée sans modification.";
            return RedirectToAction(nameof(Review),new{id,area="AkibaQuiz.Api"});
        }
        catch(KeyNotFoundException){return NotFound();}
        catch(ApiValidationException e){return BadRequest(e.Message);}
        catch(ApiConflictException e)
        {
            ViewData["PublishError"]=e.Message;
            Response.StatusCode=409;
            return await ReviewCore(id,ct);
        }
    }

    [HttpGet]
    [Admin("AkibaQuizz/Publications/Download","AkibaQuizzPublicationDownload")]
    public async Task<IActionResult> Download(long id,long version,CancellationToken ct)
    {
        if(!await Allowed())return Forbid();
        if(id<=0||version<=0||!ModelState.IsValid)return BadRequest();
        try
        {
            var file=await publications.SnapshotAsync(id,version,ct);
            if(file is null)return NotFound();
            Response.Headers["X-Akiba-SHA256"]=file.Info.SnapshotSha256;
            return File(file.Bytes,"application/json",$"game-{id}-v{version}.json");
        }
        catch(ApiConflictException e){return Conflict(e.Message);}
    }
}
