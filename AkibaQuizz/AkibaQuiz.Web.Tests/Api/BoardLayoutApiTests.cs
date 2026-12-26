using AkibaQuiz.Api.Controllers;
using AkibaQuiz.Api.Security;
using AkibaQuiz.Application.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;
using Xunit;

namespace AkibaQuiz.Web.Tests.Api;

public sealed class BoardLayoutApiTests
{
    private sealed class Denied:IAuthorizationService
    {
        public Task<AuthorizationResult> AuthorizeAsync(ClaimsPrincipal user,object? resource,IEnumerable<IAuthorizationRequirement> requirements)
            =>Task.FromResult(AuthorizationResult.Failed());
        public Task<AuthorizationResult> AuthorizeAsync(ClaimsPrincipal user,object? resource,string policyName)
            =>Task.FromResult(AuthorizationResult.Failed());
    }
    [Fact]
    public async Task OrchardDeniesUnauthorizedReadAndWrite()
    {
        var c=new BoardLayoutCatalogController(null!,null!,new Denied());
        c.ControllerContext=new ControllerContext{HttpContext=new Microsoft.AspNetCore.Http.DefaultHttpContext()};
        var ct=CancellationToken.None;
        Assert.IsType<ForbidResult>(await c.Index(ct));
        Assert.IsType<ForbidResult>(await c.Edit(1,ct));
        Assert.IsType<ForbidResult>(await c.Data(1,ct));
        Assert.IsType<ForbidResult>(await c.Create(1,ct));
        Assert.IsType<ForbidResult>(await c.CreateSave(1,"test",ct));
        Assert.IsType<ForbidResult>(await c.Save(1,"{}",ct));
    }
    [Fact]
    public void ApiAndOrchardMutationProtection()
    {
        Assert.Contains(typeof(BoardLayoutsController).GetCustomAttributes(false),a=>a is TypeFilterAttribute f&&f.ImplementationType==typeof(AdminApiKeyFilter));
        Assert.Contains(typeof(BoardLayoutsController).GetCustomAttributes(false),a=>a is ResponseCacheAttribute r&&r.NoStore);
        foreach(var name in new[]{"CreateSave","Save"})
            Assert.Contains(typeof(BoardLayoutCatalogController).GetMethod(name)!.GetCustomAttributes(false),a=>a is ValidateAntiForgeryTokenAttribute);
    }
}
