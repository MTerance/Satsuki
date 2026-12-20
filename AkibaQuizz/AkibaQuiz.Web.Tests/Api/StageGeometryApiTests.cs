using AkibaQuiz.Api.Controllers;
using AkibaQuiz.Api.Security;
using AkibaQuiz.Application.Interfaces;
using AkibaQuiz.Contracts.Models.Stages;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;
using Xunit;

namespace AkibaQuiz.Web.Tests.Api;

public sealed class StageGeometryApiTests
{
    private sealed class Stub:IStageGeometryService
    {
        public Task<StageGeometryPage?> HistoryAsync(long id,int page,int size,CancellationToken ct)
            =>Task.FromResult<StageGeometryPage?>(id==1?new(id,[],0,page,size):null);
        public Task<StageGeometryDetail?> GetAsync(long id,CancellationToken ct)=>Task.FromResult<StageGeometryDetail?>(null);
        public Task<byte[]?> ExportAsync(long id,CancellationToken ct)=>Task.FromResult<byte[]?>(null);
    }
    private sealed class Denied:IAuthorizationService
    {
        public Task<AuthorizationResult> AuthorizeAsync(ClaimsPrincipal user,object? resource,IEnumerable<IAuthorizationRequirement> requirements)
            =>Task.FromResult(AuthorizationResult.Failed());
        public Task<AuthorizationResult> AuthorizeAsync(ClaimsPrincipal user,object? resource,string policyName)
            =>Task.FromResult(AuthorizationResult.Failed());
    }
    [Fact]
    public async Task ReadRoutesAndAdminProtection()
    {
        var c=new StageGeometriesController(new Stub());var ct=CancellationToken.None;
        Assert.IsType<OkObjectResult>(await c.History(1,ct));
        Assert.IsType<BadRequestObjectResult>(await c.History(0,ct));
        Assert.IsType<NotFoundResult>(await c.History(42,ct));
        Assert.IsType<NotFoundResult>(await c.Detail(42,ct));
        Assert.IsType<BadRequestObjectResult>(await c.Package(0,ct));
        Assert.Contains(typeof(StageGeometriesController).GetCustomAttributes(false),a=>a is TypeFilterAttribute f&&f.ImplementationType==typeof(AdminApiKeyFilter));
        Assert.Contains(typeof(StageGeometriesController).GetCustomAttributes(false),a=>a is ResponseCacheAttribute r&&r.NoStore);
    }
    [Fact]
    public async Task DeniedOrchardUserCannotAccessGeometry()
    {
        var c=new StageGeometryCatalogController(new Stub(),new Denied());
        c.ControllerContext=new ControllerContext{HttpContext=new Microsoft.AspNetCore.Http.DefaultHttpContext()};
        Assert.IsType<ForbidResult>(await c.History(1,CancellationToken.None));
        Assert.IsType<ForbidResult>(await c.Detail(1,CancellationToken.None));
        Assert.IsType<ForbidResult>(await c.Package(1,CancellationToken.None));
    }
}
