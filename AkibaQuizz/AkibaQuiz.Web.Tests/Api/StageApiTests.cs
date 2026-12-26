using System.Security.Claims;
using AkibaQuiz.Api.Controllers;
using AkibaQuiz.Api.Security;
using AkibaQuiz.Application.Interfaces;
using AkibaQuiz.Contracts.Models.Stages;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace AkibaQuiz.Web.Tests.Api;

public sealed class StageApiTests
{
    private static readonly CancellationToken Ct=CancellationToken.None;
    private sealed class Stub : IStageService
    {
        public int Writes {get;private set;}
        public bool Created {get;set;}=true;
        public Task<StagePage> SearchAsync(StageSearchQuery query,CancellationToken ct)
            =>Task.FromResult(new StagePage([],0,query.Page,query.PageSize));
        public Task<StageHistoryPage?> HistoryAsync(long stageId,int page,int pageSize,CancellationToken ct)
            =>Task.FromResult<StageHistoryPage?>(null);
        public Task<StageCaptureDetail?> GetCaptureAsync(long captureId,CancellationToken ct)
            =>Task.FromResult<StageCaptureDetail?>(null);
        public Task<StageCaptureFile?> GetFileAsync(long captureId,CancellationToken ct)
            =>Task.FromResult<StageCaptureFile?>(null);
        public Task<byte[]?> ExportAsync(long captureId,CancellationToken ct)=>Task.FromResult<byte[]?>(null);
        public Task<StageImportResult> ImportAsync(Stream archive,CancellationToken ct)
        {
            Writes++;
            return Task.FromResult(new StageImportResult(Created,new StageCaptureDetail(
                new StageCaptureSummary(1,1,1,"uid://test","Test","res://Test.tscn","a","x","x",1,1,"x"),null!)));
        }
    }

    private sealed class Permission(bool allow) : IAuthorizationService
    {
        private Task<AuthorizationResult> Result()=>Task.FromResult(allow?AuthorizationResult.Success():AuthorizationResult.Failed());
        public Task<AuthorizationResult> AuthorizeAsync(ClaimsPrincipal user,object? resource,IEnumerable<IAuthorizationRequirement> requirements)=>Result();
        public Task<AuthorizationResult> AuthorizeAsync(ClaimsPrincipal user,object? resource,string policyName)=>Result();
    }

    [Fact]
    public async Task ImportReportsCreatedThenIdempotentAndRejectsEmpty()
    {
        var stub=new Stub();var controller=new StagesController(stub);
        using var mem=new MemoryStream([1,2,3]);
        var file=new FormFile(mem,0,mem.Length,"package","sample.zip");
        Assert.IsType<CreatedAtActionResult>(await controller.Import(file,Ct));
        stub.Created=false;
        Assert.IsType<OkObjectResult>(await controller.Import(file,Ct));
        Assert.IsType<BadRequestObjectResult>(await controller.Import(null,Ct));
        Assert.Equal(2,stub.Writes);
    }

    [Fact]
    public async Task ReadRoutesRejectMissingIdentifiers()
    {
        var controller=new StagesController(new Stub());
        Assert.IsType<OkObjectResult>(await controller.All(new StageSearchQuery(),Ct));
        Assert.IsType<BadRequestObjectResult>(await controller.Capture(0,Ct));
        Assert.IsType<NotFoundResult>(await controller.Capture(42,Ct));
        Assert.IsType<NotFoundResult>(await controller.History(42,Ct));
        Assert.IsType<NotFoundResult>(await controller.Map(42,Ct));
        Assert.IsType<NotFoundResult>(await controller.Package(42,Ct));
    }

    [Fact]
    public async Task DeniedOrchardUserCannotReadOrImport()
    {
        var stub=new Stub();var controller=new StageCatalogController(stub,new Permission(false));
        controller.ControllerContext=new ControllerContext {HttpContext=new DefaultHttpContext
        {User=new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name,"test")],"Tests"))}};
        Assert.IsType<ForbidResult>(await controller.Index(new StageSearchQuery(),Ct));
        Assert.IsType<ForbidResult>(await controller.Import(null,Ct));
        Assert.IsType<ForbidResult>(await controller.Map(1,Ct));
        Assert.Equal(0,stub.Writes);
    }

    [Fact]
    public void AdminProtectionAndAntiforgeryAreExplicit()
    {
        Assert.Contains(typeof(StagesController).GetCustomAttributes(false),a=>a is TypeFilterAttribute f && f.ImplementationType==typeof(AdminApiKeyFilter));
        Assert.Contains(typeof(StagesController).GetCustomAttributes(false),a=>a is ResponseCacheAttribute r && r.NoStore);
        Assert.NotEmpty(typeof(StageCatalogController).GetCustomAttributes(typeof(AuthorizeAttribute),false));
        var import=typeof(StageCatalogController).GetMethod(nameof(StageCatalogController.Import))!;
        Assert.NotEmpty(import.GetCustomAttributes(typeof(ValidateAntiForgeryTokenAttribute),false));
    }
}
