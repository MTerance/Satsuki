using AkibaQuiz.Api.Health;
using AkibaQuiz.Api.Navigation;
using AkibaQuiz.Api.Security;
using AkibaQuiz.Application.Interfaces;
using AkibaQuiz.Application.Interfaces.Dashboard;
using AkibaQuiz.Application.Interfaces.References;
using AkibaQuiz.Application.Interfaces.Media;
using AkibaQuiz.Application.Services.Media;
using AkibaQuiz.Contracts.Models.Media;
using AkibaQuiz.Infrastructure.Media.Processing;
using AkibaQuiz.Infrastructure.Media.Caching;
using AkibaQuiz.Api.Adapters.Media;
using AkibaQuiz.Application.Services;
using AkibaQuiz.Application.Services.Dashboard;
using AkibaQuiz.Application.Services.References;
using AkibaQuiz.Infrastructure.Auditing;
using AkibaQuiz.Infrastructure.Database;
using AkibaQuiz.Infrastructure.Repositories;
using AkibaQuiz.Infrastructure.Repositories.Dashboard;
using AkibaQuiz.Infrastructure.Repositories.References;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using OrchardCore.Modules;
using OrchardCore.Navigation;
using OrchardCore.Security.Permissions;

namespace AkibaQuiz.Api;

public sealed class Startup : StartupBase
{
    public override void ConfigureServices(IServiceCollection services)
    {
        var connectionString = Environment.GetEnvironmentVariable("AKIBA_DB_PATH");
        if (string.IsNullOrEmpty(connectionString))
        {
            throw new InvalidOperationException("The AKIBA_DB_PATH environment variable is not set.");
        }

        services.AddSingleton(
            new SqliteConnectionFactory(connectionString));

        services.AddHealthChecks().AddCheck<SqliteReadinessHealthCheck>(name: "akibaquiz-sqlite",
    failureStatus: HealthStatus.Unhealthy,
    tags: ["ready"],
    timeout: TimeSpan.FromSeconds(3));
        services.AddHttpContextAccessor();
        services.AddScoped<CielCatalogApiKeyFilter>();
        services.AddScoped<AuditTrail>();
        services.AddScoped<IMediaLibraryReader,OrchardMediaLibraryReader>();
        services.AddScoped<MediaLibraryQueryService>();
        services.AddSingleton<MediaProcessingOptions>(_ =>
        {
            var options = new MediaProcessingOptions
            {
                FFmpegPath =
                    Environment.GetEnvironmentVariable(
                        "AKIBA_FFMPEG_PATH")
                    ?? "ffmpeg",

                FFprobePath =
                    Environment.GetEnvironmentVariable(
                        "AKIBA_FFPROBE_PATH")
                    ?? "ffprobe",

                CachePath =
                    Environment.GetEnvironmentVariable(
                        "AKIBA_MEDIA_CACHE_PATH")
                    ?? string.Empty,

                TempPath =
                    Environment.GetEnvironmentVariable(
                        "AKIBA_MEDIA_TEMP_PATH")
                    ?? string.Empty
            };

            MediaProcessingOptionsValidator.Validate(
                options);

            return options;
        });
        // ============================================
        // MOTEUR DE TRAITEMENT MULTIMEDIA
        // ============================================

        services.AddSingleton<MediaProcessRunner>();

        services.AddSingleton<
            IMediaProcessor,
            FFmpegMediaProcessor>();


        // ============================================
        // STOCKAGE TEMPORAIRE
        // ============================================

        services.AddSingleton<
            IMediaTemporaryFileService,
            MediaTemporaryFileService>();


        // ============================================
        // CACHE MULTIMEDIA
        // ============================================

        services.AddSingleton<
            IMediaThumbnailCache,
            FileSystemMediaThumbnailCache>();


        // ============================================
        // ORCHESTRATION APPLICATIVE
        // ============================================

        services.AddScoped<MediaThumbnailService>();
        services.AddScoped<MediaMetadataService>();
        services.AddScoped<IMediaStorageProvider, OrchardMediaStorageAdapter>();
        services.AddScoped<IMediaStorageProvider, OrchardMediaStorageAdapter>();
        services.AddScoped<IMediaPreviewService, MediaPreviewService>();
        services.AddScoped<ITagLookupRepository, TagLookupRepository>();
        services.AddScoped<ITagLookupService, TagLookupService>();
        services.AddScoped<IAuditEventReader, SqLiteAuditEventRepository>();
        services.AddScoped<IAuditActorProvider, HttpAuditActorProvider>();
        services.AddScoped<IPermissionProvider, QuizPermissionProvider>();
        services.AddScoped<IMediaCatalogRepository, MediaCatalogRepository>();
        services.AddScoped<IMediaCatalogService, MediaCatalogService>();
        services.AddScoped<IQuestionCatalogRepository, QuestionCatalogRepository>();
        services.AddScoped<IQuestionCatalogService, QuestionCatalogService>();
        services.AddScoped<IQcmRepository, QcmRepository>();
        services.AddScoped<IReferenceRepository, ReferenceRepository>();
        services.AddScoped<IQuestionRepository, QuestionRepository>();
        services.AddScoped<IGameRepository, GameRepository>();
        services.AddScoped<IMultimodeGameRepository, MultimodeGameRepository>();
        services.AddScoped<IMultimodeGameService, MultimodeGameService>();
        services.AddScoped<IBoardLayoutRepository, BoardLayoutRepository>();
        services.AddScoped<IBoardLayoutService, BoardLayoutService>();
        services.AddScoped<IBoardGameplayRepository, BoardGameplayRepository>();
        services.AddScoped<IBoardGameplayService, BoardGameplayService>();
        services.AddScoped<IBoardMechanicRepository, BoardMechanicRepository>();
        services.AddScoped<IBoardMechanicService, BoardMechanicService>();
        services.AddScoped<IGamePublicationService, GamePublicationRepository>();
        services.AddScoped<IBoardRuleRepository, BoardRuleRepository>();
        services.AddScoped<IBoardRuleService, BoardRuleService>();
        services.AddScoped<IStageRepository, StageRepository>();
        services.AddScoped<IStageGeometryRepository, StageGeometryRepository>();
        services.AddScoped<IStageGeometryService, StageGeometryService>();
        services.AddScoped<IStageService, StageService>();
        services.AddScoped<IChallengeRepository, ChallengeRepository>();
        services.AddScoped<IQuickChallengeService, QuickChallengeRepository>();
        services.AddScoped<IChallengeService, ChallengeService>();
        services.AddScoped<IQuestionService, QuestionService>();
        services.AddScoped<IQcmService, QcmService>();
        services.AddScoped<IGameService, GameService>();
        services.AddScoped<IReferenceService, ReferenceService>();
        services.AddScoped<IQuizDashboardRepository, QuizDashboardRepository>();
        services.AddScoped<IQuizDashboardService, QuizDashboardService>();
        services.AddNavigationProvider<QuizStudioAdminMenu>();
        services.AddScoped<AdminApiKeyFilter>();
        services.AddScoped<ApiExceptionFilter>();
    }
}
