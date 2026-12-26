using AkibaQuiz.Api.Admin.Boards;
using AkibaQuiz.Api.Controllers;
using AkibaQuiz.Application.Interfaces;
using AkibaQuiz.Contracts.Models.Stages;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;
using Xunit;

namespace AkibaQuiz.Web.Tests.Api;

public sealed class BoardLayoutCreationNavigationTests
{
    private static readonly CancellationToken Ct=CancellationToken.None;
    private static readonly StageCaptureSummary Capture=new(3,2,1,"uid://test","Test","res://Test.tscn","revision","utc","utc",100,100,"hash");
    private static readonly StageGeometrySummary Revision=new(7,2,3,"profile",1,"surfaceRevision","utc","utc",33,45);

    private sealed class Authorization(bool allow):IAuthorizationService
    {
        private Task<AuthorizationResult> Result()=>Task.FromResult(allow?AuthorizationResult.Success():AuthorizationResult.Failed());
        public Task<AuthorizationResult> AuthorizeAsync(ClaimsPrincipal user,object? resource,IEnumerable<IAuthorizationRequirement> requirements)=>Result();
        public Task<AuthorizationResult> AuthorizeAsync(ClaimsPrincipal user,object? resource,string policyName)=>Result();
    }

    private sealed class Stages:IStageService
    {
        public int SearchCalls;
        public int HistoryCalls;
        public int CaptureCalls;
        public Task<StagePage> SearchAsync(StageSearchQuery query,CancellationToken ct)
        {
            SearchCalls++;
            return Task.FromResult(new StagePage([new StageSummary(2,"uid://test",1,Capture)],1,query.Page,query.PageSize));
        }
        public Task<StageHistoryPage?> HistoryAsync(long stageId,int page,int pageSize,CancellationToken ct)
        {
            HistoryCalls++;
            return Task.FromResult<StageHistoryPage?>(stageId==2?new StageHistoryPage(2,"uid://test",[Capture],1,page,pageSize):null);
        }
        public Task<StageCaptureDetail?> GetCaptureAsync(long captureId,CancellationToken ct)
        {
            CaptureCalls++;
            return Task.FromResult<StageCaptureDetail?>(captureId==3?new(Capture,null!):null);
        }
        public Task<StageCaptureFile?> GetFileAsync(long captureId,CancellationToken ct)=>throw new NotSupportedException();
        public Task<StageImportResult> ImportAsync(Stream archive,CancellationToken ct)=>throw new NotSupportedException();
        public Task<byte[]?> ExportAsync(long captureId,CancellationToken ct)=>throw new NotSupportedException();
    }

    private sealed class Geometries(bool empty=false):IStageGeometryService
    {
        public int HistoryCalls;
        public Task<StageGeometryPage?> HistoryAsync(long captureId,int page,int pageSize,CancellationToken ct)
        {
            HistoryCalls++;
            IReadOnlyList<StageGeometrySummary> items=empty?[]:[Revision];
            return Task.FromResult<StageGeometryPage?>(captureId==3?new StageGeometryPage(captureId,items,items.Count,page,pageSize):null);
        }
        public Task<StageGeometryDetail?> GetAsync(long id,CancellationToken ct)=>throw new NotSupportedException();
        public Task<byte[]?> ExportAsync(long id,CancellationToken ct)=>throw new NotSupportedException();
    }

    private static BoardLayoutCatalogController Controller(IStageGeometryService geometry,bool allow=true)
    {
        // Any unintended board mutation in the wizard would fail because boards is null.
        var c=new BoardLayoutCatalogController(null!,geometry,new Authorization(allow));
        c.ControllerContext=new ControllerContext{HttpContext=new Microsoft.AspNetCore.Http.DefaultHttpContext()};
        return c;
    }
    private static BoardLayoutCreationVm Model(IActionResult r)=>Assert.IsType<BoardLayoutCreationVm>(Assert.IsType<ViewResult>(r).Model);

    [Fact]
    public async Task StartsFromPlateauxAndAllowsDecorCaptureGeometrySelection()
    {
        var stages=new Stages();var geometries=new Geometries();var c=Controller(geometries);
        var step1=Model(await c.New(Ct,stages,text:"Test",page:1));
        Assert.Equal("Test",step1.Text);Assert.Equal(2L,Assert.Single(step1.Stages!.Items).Id);
        Assert.Null(step1.Captures);Assert.Null(step1.Geometries);
        var step2=Model(await c.New(Ct,stages,stageId:2));
        Assert.Equal(2L,step2.StageId!.Value);Assert.Equal(3L,Assert.Single(step2.Captures!.Items).Id);
        Assert.Null(step2.Geometries);
        var step3=Model(await c.New(Ct,stages,stageId:2,captureId:3));
        Assert.Equal(3L,step3.CaptureId!.Value);Assert.Equal(7L,Assert.Single(step3.Geometries!.Items).Id);
        Assert.Equal(1,stages.SearchCalls);Assert.Equal(1,stages.HistoryCalls);Assert.Equal(1,geometries.HistoryCalls);
    }

    [Fact]
    public async Task EmptyGeometryListIsNotImplicitCreation()
    {
        var c=Controller(new Geometries(empty:true));
        var m=Model(await c.New(Ct,new Stages(),captureId:3));
        Assert.Equal(2L,m.StageId!.Value);Assert.Empty(m.Geometries!.Items);
    }

    [Fact]
    public async Task InvalidStageCaptureCombinationAndUnauthorizedUserAreRejected()
    {
        var stages=new Stages();var geometries=new Geometries();var allowed=Controller(geometries);
        Assert.IsType<BadRequestObjectResult>(await allowed.New(Ct,stages,stageId:99,captureId:3));
        Assert.IsType<BadRequestObjectResult>(await allowed.New(Ct,stages,page:0));
        Assert.IsType<NotFoundResult>(await allowed.New(Ct,stages,stageId:99));
        Assert.IsType<NotFoundResult>(await allowed.New(Ct,stages,captureId:99));
        var denied=Controller(geometries,allow:false);
        Assert.IsType<ForbidResult>(await denied.New(Ct,stages,stageId:2,captureId:3));
        Assert.Equal(0,geometries.HistoryCalls);
    }
}
