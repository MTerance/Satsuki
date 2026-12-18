using System.Security.Claims;
using System.Text.Json;
using AkibaQuiz.Api.Admin.Challenges;
using AkibaQuiz.Api.Controllers;
using AkibaQuiz.Api.Security;
using AkibaQuiz.Application.Interfaces;
using AkibaQuiz.Contracts.Models;
using AkibaQuiz.Contracts.Models.Challenges;
using AkibaQuiz.Contracts.Requests;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace AkibaQuiz.Web.Tests.Api;

public sealed class ChallengeApiTests
{
    private static readonly CancellationToken Ct = CancellationToken.None;

    private sealed class StubService : IChallengeService
    {
        public SaveChallengeRequest? LastRequest { get; private set; }
        public long? LastId { get; private set; }
        public int Writes { get; private set; }
        public bool MissingUpdate { get; set; }
        private static ChallengeDraft Draft(long id, SaveChallengeRequest request) => new()
        {
            Challenge = new ChallengeSummary(id, request.Name, request.TypeCode,
                (request.ExpectedRevision ?? 0) + 1, request.IsArchived, request.ModeTags),
            ConfigurationSchemaVersion = 1, IdQuestionAnswer = request.IdQuestionAnswer,
            IdQCMQuestion = request.IdQCMQuestion, IdMedia = request.IdMedia, BaseChallengeId = request.BaseChallengeId,
            Estimation = request.Estimation, Video = request.Video,
            Author = "test", CreatedAtUtc = "x", UpdatedAtUtc = "x"
        };
        public Task<IReadOnlyList<ChallengeTypeModel>> GetTypesAsync(CancellationToken ct)
            => Task.FromResult<IReadOnlyList<ChallengeTypeModel>>([]);
        public Task<ChallengePage> SearchAsync(ChallengeSearchQuery query, CancellationToken ct)
            => Task.FromResult(new ChallengePage([], 0, query.Page, query.PageSize));
        public Task<ChallengeDraft?> GetByIdAsync(long id, CancellationToken ct)
            => Task.FromResult<ChallengeDraft?>(null);
        public Task<ChallengeDraft> SaveAsync(long? id, SaveChallengeRequest request, CancellationToken ct)
        {
            if (MissingUpdate && id.HasValue) throw new KeyNotFoundException();
            LastId = id;
            LastRequest = request;
            Writes++;
            return Task.FromResult(Draft(id ?? 1, request));
        }
    }

    private sealed class PermissionStub(bool allow) : IAuthorizationService
    {
        private Task<AuthorizationResult> Result() => Task.FromResult(allow ? AuthorizationResult.Success() : AuthorizationResult.Failed());
        public Task<AuthorizationResult> AuthorizeAsync(ClaimsPrincipal user, object? resource,
            IEnumerable<IAuthorizationRequirement> requirements) => Result();
        public Task<AuthorizationResult> AuthorizeAsync(ClaimsPrincipal user, object? resource, string policyName) => Result();
    }

    private static ChallengeCatalogController Admin(StubService service, bool allow)
    {
        var controller = new ChallengeCatalogController(service, null!, null!, null!, new PermissionStub(allow));
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(
                    [new Claim(ClaimTypes.Name, "test")], "Tests"))
            }
        };
        return controller;
    }

    [Fact]
    public async Task AdminApiUsesReadAndWriteContract()
    {
        var service = new StubService();
        var controller = new ChallengesController(service);
        Assert.IsType<OkObjectResult>(await controller.Types(Ct));
        Assert.IsType<OkObjectResult>(await controller.All(new ChallengeSearchQuery(), Ct));
        var request = new SaveChallengeRequest
        {
            Name = "Question", TypeCode = ChallengeTypeCodes.QuestionAnswer, ModeTags = [GameModeTags.Rush],
            IdQuestionAnswer = 8
        };
        var created = Assert.IsType<CreatedAtActionResult>(await controller.Create(request, Ct));
        Assert.Equal(1L, Assert.IsType<ChallengeDraft>(created.Value).Challenge.Id);
        request.ExpectedRevision = 1;
        var updated = Assert.IsType<OkObjectResult>(await controller.Update(1, request, Ct));
        Assert.Equal(2L, Assert.IsType<ChallengeDraft>(updated.Value).Challenge.Revision);
        Assert.Equal(1L, service.LastId!.Value);
        Assert.Equal(2, service.Writes);
    }

    [Fact]
    public async Task InvalidAndMissingIdsRejected()
    {
        var controller = new ChallengesController(new StubService { MissingUpdate = true });
        Assert.IsType<BadRequestObjectResult>(await controller.Get(0, Ct));
        Assert.IsType<NotFoundResult>(await controller.Get(1, Ct));
        Assert.IsType<BadRequestObjectResult>(await controller.Update(0, new SaveChallengeRequest(), Ct));
        Assert.IsType<NotFoundResult>(await controller.Update(1, new SaveChallengeRequest(), Ct));
    }

    [Theory]
    [InlineData("""{"name":"Test","typeCode":"ESTIMATION","author":"forged"}""")]
    [InlineData("""{"name":"Test","typeCode":"ESTIMATION","estimation":{"prompt":"X","forged":123}}""")]
    public void StrictWriteJsonRejectsForeignFields(string json)
    {
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<SaveChallengeRequest>(json,
            new JsonSerializerOptions(JsonSerializerDefaults.Web)));
    }

    [Fact]
    public async Task OrchardPermissionsAreCheckedBeforeReadOrWrite()
    {
        var service = new StubService();
        var controller = Admin(service, false);
        Assert.IsType<ForbidResult>(await controller.Index(new ChallengeSearchQuery(), Ct));
        Assert.IsType<ForbidResult>(await controller.Edit(null, Ct));
        Assert.IsType<ForbidResult>(await controller.Save(new ChallengeEditVm(), Ct));
        Assert.IsType<ForbidResult>(await controller.QuestionLookup(new QuestionCatalogQuery(), Ct));
        Assert.IsType<ForbidResult>(await controller.BaseLookup(null, 1, Ct));
        Assert.IsType<ForbidResult>(await controller.VideoLookup("QCM", 1, Ct));
        Assert.Equal(0, service.Writes);
    }

    [Fact]
    public async Task OrchardDecimalInputAcceptsFrenchNotation()
    {
        var service = new StubService();
        var controller = Admin(service, true);
        var form = new ChallengeEditVm
        {
            Name = "Estimation", TypeCode = ChallengeTypeCodes.Estimation, Arcade = true,
            EstimationPrompt = "Combien ?", ExpectedValue = "12,5", Tolerance = "0.5"
        };
        Assert.IsType<RedirectToActionResult>(await controller.Save(form, Ct));
        Assert.Equal(12.5m, service.LastRequest!.Estimation!.ExpectedValue!.Value);
        Assert.Equal(0.5m, service.LastRequest.Estimation.Tolerance!.Value);
    }

    [Fact]
    public void ApiAndMvcHaveDistinctAuthenticationBoundary()
    {
        var attrs = typeof(ChallengesController).GetCustomAttributes(false);
        Assert.Contains(attrs, a => a is TypeFilterAttribute f && f.ImplementationType == typeof(AdminApiKeyFilter));
        Assert.Contains(attrs, a => a is ResponseCacheAttribute r && r.NoStore);
        Assert.Contains(attrs, a => a is IgnoreAntiforgeryTokenAttribute);
        Assert.NotEmpty(typeof(ChallengeCatalogController).GetCustomAttributes(typeof(AuthorizeAttribute), false));
        Assert.NotEmpty(typeof(ChallengeCatalogController).GetMethod(nameof(ChallengeCatalogController.Save))!
            .GetCustomAttributes(typeof(ValidateAntiForgeryTokenAttribute), false));
    }
}
