using AkibaQuiz.Application.Auditing;
using AkibaQuiz.Application.Interfaces;
using AkibaQuiz.Application.Services;
using AkibaQuiz.Contracts;
using AkibaQuiz.Contracts.Models;
using AkibaQuiz.Contracts.Models.Challenges;
using AkibaQuiz.Contracts.Requests;
using AkibaQuiz.Infrastructure.Auditing;
using AkibaQuiz.Infrastructure.Database;
using AkibaQuiz.Infrastructure.Repositories;
using Dapper;
using Microsoft.Data.Sqlite;
using Xunit;

namespace AkibaQuiz.Infrastructure.Tests.Challenges;

public sealed class ChallengeRepositoryTests
{
    private static readonly CancellationToken Ct = CancellationToken.None;

    private sealed class Actor(string name = "mvp-e-tests") : IAuditActorProvider
    {
        public AuditActor GetCurrent() => new("System", name, null);
    }

    private static string ReadRepositoryFile(string relative)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, relative);
            if (File.Exists(path)) return File.ReadAllText(path);
        }
        throw new FileNotFoundException(relative);
    }

    private const string Seed = """
        INSERT INTO SchemaMigrations VALUES('MVP-A-001','x'),('MVP-B-001','x');
        INSERT INTO GameModes(Id,Name,Tag,DateCreation,DateUpdated,Author) VALUES
            (1,'Arcade','ARCADE','x','x','test'),(2,'Rush','AKIBA_RUSH','x','x','test'),(3,'Quest','AKIBA_QUEST','x','x','test');
        INSERT INTO Categories(Id,Name) VALUES(1,'Anime');
        INSERT INTO QuestionsAnswers(Id,Question,Answer,IdCategory,CreationDate,LastUpdateDate,Author)
            VALUES(8,'Studio ?','Sunrise',1,'2026-01-01','2026-01-01','test');
        INSERT INTO QCMQuestion(Id,Question,CreationDate,LastUpdatedTDate,Author,IdCategory)
            VALUES(7,'Vrai ou faux ?','2026-01-01','2026-01-01','test',1),
                  (9,'Deux studios ?','2026-01-01','2026-01-01','test',1);
        INSERT INTO QCMAnswer(Id,Answer) VALUES(1,'Vrai'),(2,'Faux'),(3,'A'),(4,'B'),(5,'C');
        INSERT INTO QCMQuizz(IdQCMQuestion,IdQCMAnswer,IsTrue) VALUES
            (7,1,'TRUE'),(7,2,'FALSE'),(9,3,'TRUE'),(9,4,'TRUE'),(9,5,'FALSE');
        INSERT INTO TypeMedia(Id,Name) VALUES(1,'Video'),(2,'Image');
        INSERT INTO Medias(Id,Filename,IdTypeMedia) VALUES(10,'test.mp4',1),(11,'test.jpg',2);
        INSERT INTO MediaQuizz(IdQuestionAnswer,IdMedia,TypeDisplay) VALUES
            (8,10,'DuringQuestion'),(8,11,'BeforeQuestion');
        INSERT INTO Games(Id,Name,Author,IdGameMode) VALUES (10,'Legacy','test',1);
        INSERT INTO GameRounds(Id,Position,IdGame) VALUES(20,1,10);
        INSERT INTO RoundQuestions(Id,Position,IdGameRound,IdQuestionAnswer) VALUES(30,1,20,8);
        INSERT INTO AuditEvents(Id,OccurredAtUtc,EntityType,EntityId,Action,ActorType,ActorId,DetailsJson)
            VALUES(5,'2026-01-01','Game',10,'Create','System','test','{}'),
                  (50,'2026-01-01','Game',10,'Update','System','test','{}');
        DELETE FROM AuditEvents WHERE Id=50;
        """;

    private sealed class Fixture : IAsyncDisposable
    {
        public string FilePath { get; } = Path.Combine(Path.GetTempPath(), $"akiba-mvp-e-{Guid.NewGuid():N}.db");
        public SqliteConnectionFactory Factory { get; private set; } = null!;
        public IChallengeService Service { get; private set; } = null!;
        public QcmRepository Qcms { get; private set; } = null!;
        public QuestionRepository Questions { get; private set; } = null!;
        public SqliteConnection Open() => new(new SqliteConnectionStringBuilder
        {
            DataSource = FilePath, ForeignKeys = true, Pooling = false
        }.ToString());

        public async Task InitializeAsync()
        {
            await using var db = Open();
            await db.OpenAsync();
            await db.ExecuteAsync(ReadRepositoryFile("database/tests/fixtures/MvpE_PreSchema.sql"));
            await db.ExecuteAsync(Seed);
            await db.ExecuteAsync(ReadRepositoryFile("database/migrations/003_MvpE_Challenges.sql"));
            Factory = new SqliteConnectionFactory(FilePath);
            var actor = new Actor();
            Service = new ChallengeService(new ChallengeRepository(Factory, actor));
            Qcms = new QcmRepository(Factory, new AuditTrail(actor));
            Questions = new QuestionRepository(Factory, new AuditTrail(actor));
        }

        public ValueTask DisposeAsync()
        {
            SqliteConnection.ClearAllPools();
            if (File.Exists(FilePath)) File.Delete(FilePath);
            return ValueTask.CompletedTask;
        }
    }

    private static SaveChallengeRequest Request(string type) => new()
    {
        Name = "Épreuve test", TypeCode = type, ModeTags = [GameModeTags.Arcade, GameModeTags.Rush],
        IdQuestionAnswer = type is ChallengeTypeCodes.QuestionAnswer or ChallengeTypeCodes.VideoExtract ? 8L : null,
        IdQCMQuestion = type is ChallengeTypeCodes.QcmSingle or ChallengeTypeCodes.TrueFalse ? 7L
            : type == ChallengeTypeCodes.QcmMultiple ? 9L : null,
        IdMedia = type == ChallengeTypeCodes.VideoExtract ? 10L : null,
        Estimation = type == ChallengeTypeCodes.Estimation ? new EstimationConfiguration
        {
            Prompt = "Combien ?", ExpectedValue = 123.45m, Tolerance = 0.05m, Unit = "km"
        } : null,
        Video = type == ChallengeTypeCodes.VideoExtract ? new VideoExtractConfiguration
        {
            StartSeconds = 1.25m, EndSeconds = 4m
        } : null
    };

    [Fact]
    public async Task QuickCreationIsAtomicIdempotentAndModeSpecific()
    {
        await using var f=new Fixture();await f.InitializeAsync();
        await using var db=f.Open();await db.OpenAsync();
        await db.ExecuteAsync("INSERT INTO Games(Id,Name,Author,IdGameMode) VALUES(11,'Rush','test',2),(12,'Quest','test',3)");
        var quick=new QuickChallengeRepository(f.Factory,new Actor());
        var request=new QuickChallengeRequest{Questions=[new("QuestionAnswer",8),new("QCM",7),new("QCM",9)]};
        await Assert.ThrowsAsync<ApiValidationException>(()=>quick.CreateForGameAsync(11,
            new(){Questions=[new("QuestionAnswer",8),new("QCM",999)]},Ct));
        Assert.Equal(0L,await db.ExecuteScalarAsync<long>("SELECT count(*) FROM Challenges"));
        var first=await quick.CreateForGameAsync(11,request,Ct);
        Assert.All(first,x=>Assert.True(x.Created));
        Assert.Equal(ChallengeTypeCodes.QcmSingle,first[1].TypeCode);
        Assert.Equal(ChallengeTypeCodes.QcmMultiple,first[2].TypeCode);
        var second=await quick.CreateForGameAsync(11,request,Ct);
        Assert.All(second,x=>Assert.False(x.Created));
        Assert.Equal(first.Select(x=>x.Id),second.Select(x=>x.Id));
        Assert.Equal(3L,await db.ExecuteScalarAsync<long>("SELECT count(*) FROM AuditEvents WHERE EntityType='Challenge'"));
        var quest=await quick.CreateForGameAsync(12,new(){Questions=[new("QuestionAnswer",8)]},Ct);
        Assert.NotEqual(first[0].Id,quest[0].Id);
        await Assert.ThrowsAsync<ApiValidationException>(()=>quick.CreateForGameAsync(10,request,Ct));
        await db.ExecuteAsync("UPDATE Games SET IsArchived=1 WHERE Id=11");
        await Assert.ThrowsAsync<ApiConflictException>(()=>quick.CreateForGameAsync(11,request,Ct));
        Assert.Empty(await db.QueryAsync("PRAGMA foreign_key_check"));
    }

    [Fact]
    public async Task MigrationPreservesRowsAndAuditHighWaterMark()
    {
        await using var f = new Fixture();
        await f.InitializeAsync();
        await using var db = f.Open();
        await db.OpenAsync();
        Assert.Equal(8L, await db.ExecuteScalarAsync<long>("SELECT count(*) FROM ChallengeTypes"));
        Assert.Equal(24L, await db.ExecuteScalarAsync<long>("SELECT count(*) FROM ChallengeTypeModes"));
        Assert.Equal(30L, await db.ExecuteScalarAsync<long>("SELECT Id FROM RoundQuestions"));
        Assert.Equal(1L, await db.ExecuteScalarAsync<long>("SELECT count(*) FROM GameDraftConfigurations"));
        Assert.Equal(5L, await db.ExecuteScalarAsync<long>("SELECT Id FROM AuditEvents"));
        Assert.Equal(50L, await db.ExecuteScalarAsync<long>("SELECT seq FROM sqlite_sequence WHERE name='AuditEvents'"));
        Assert.Empty(await db.QueryAsync("PRAGMA foreign_key_check"));
        Assert.Equal("ok", await db.ExecuteScalarAsync<string>("PRAGMA integrity_check"));
        var result = await f.Service.SaveAsync(null, Request(ChallengeTypeCodes.QuestionAnswer), Ct);
        Assert.Equal(1L, result.Challenge.Revision);
        Assert.Equal(51L, await db.ExecuteScalarAsync<long>("SELECT Id FROM AuditEvents WHERE EntityType='Challenge'"));
    }

    [Theory]
    [InlineData(ChallengeTypeCodes.QuestionAnswer)]
    [InlineData(ChallengeTypeCodes.QcmSingle)]
    [InlineData(ChallengeTypeCodes.TrueFalse)]
    [InlineData(ChallengeTypeCodes.QcmMultiple)]
    [InlineData(ChallengeTypeCodes.Estimation)]
    [InlineData(ChallengeTypeCodes.VideoExtract)]
    public async Task BaseTypesRoundTrip(string type)
    {
        await using var f = new Fixture();
        await f.InitializeAsync();
        var request = Request(type);
        var created = await f.Service.SaveAsync(null, request, Ct);
        var result = (await f.Service.GetByIdAsync(created.Challenge.Id, Ct))!;
        Assert.Equal(type, result.Challenge.TypeCode);
        Assert.Equal(1L, result.Challenge.Revision);
        Assert.Equal(1, result.ConfigurationSchemaVersion);
        Assert.Equal(request.IdQuestionAnswer, result.IdQuestionAnswer);
        Assert.Equal(request.IdQCMQuestion, result.IdQCMQuestion);
        Assert.Equal(request.IdMedia, result.IdMedia);
        Assert.Equal(new[] { GameModeTags.Arcade, GameModeTags.Rush }, result.Challenge.ModeTags);
        if (type == ChallengeTypeCodes.Estimation) Assert.Equal(123.45m, result.Estimation!.ExpectedValue!.Value);
        if (type == ChallengeTypeCodes.VideoExtract) Assert.Equal(1.25m, result.Video!.StartSeconds!.Value);
    }

    [Theory]
    [InlineData(ChallengeTypeCodes.Risk)]
    [InlineData(ChallengeTypeCodes.AllOrNothing)]
    public async Task MechanicsReferenceBaseWithoutDuplication(string type)
    {
        await using var f = new Fixture();
        await f.InitializeAsync();
        var basis = await f.Service.SaveAsync(null, Request(ChallengeTypeCodes.Estimation), Ct);
        var request = Request(type);
        request.BaseChallengeId = basis.Challenge.Id;
        var result = await f.Service.SaveAsync(null, request, Ct);
        Assert.Equal(basis.Challenge.Id, result.BaseChallengeId!.Value);
        Assert.Null(result.IdQuestionAnswer);
        Assert.Null(result.Estimation);
        request.BaseChallengeId = result.Challenge.Id;
        await Assert.ThrowsAsync<ApiValidationException>(() => f.Service.SaveAsync(null, request, Ct));
    }

    [Fact]
    public async Task CompatibilityDependencyAndArchiveAreProtected()
    {
        await using var f = new Fixture();
        await f.InitializeAsync();
        var create = Request(ChallengeTypeCodes.QuestionAnswer);
        var basis = await f.Service.SaveAsync(null, create, Ct);
        var wrapper = Request(ChallengeTypeCodes.Risk);
        wrapper.BaseChallengeId = basis.Challenge.Id;
        wrapper.ModeTags = [GameModeTags.Quest];
        await Assert.ThrowsAsync<ApiConflictException>(() => f.Service.SaveAsync(null, wrapper, Ct));
        wrapper.ModeTags = [GameModeTags.Rush];
        var dependent = await f.Service.SaveAsync(null, wrapper, Ct);

        create.ExpectedRevision = basis.Challenge.Revision;
        create.ModeTags = [GameModeTags.Arcade];
        await Assert.ThrowsAsync<ApiConflictException>(() => f.Service.SaveAsync(basis.Challenge.Id, create, Ct));
        create.ModeTags = [GameModeTags.Arcade, GameModeTags.Rush];
        create.IsArchived = true;
        await Assert.ThrowsAsync<ApiConflictException>(() => f.Service.SaveAsync(basis.Challenge.Id, create, Ct));

        wrapper.ExpectedRevision = dependent.Challenge.Revision;
        wrapper.IsArchived = true;
        await f.Service.SaveAsync(dependent.Challenge.Id, wrapper, Ct);
        var archived = await f.Service.SaveAsync(basis.Challenge.Id, create, Ct);
        Assert.True(archived.Challenge.IsArchived);
        wrapper.IsArchived = false;
        wrapper.ExpectedRevision = 2;
        await Assert.ThrowsAsync<ApiConflictException>(() => f.Service.SaveAsync(dependent.Challenge.Id, wrapper, Ct));
    }

    [Fact]
    public async Task QcmCardinalityAndTrueFalseAreValidated()
    {
        await using var f = new Fixture();
        await f.InitializeAsync();
        var wrongSingle = Request(ChallengeTypeCodes.QcmSingle);
        wrongSingle.IdQCMQuestion = 9;
        await Assert.ThrowsAsync<ApiValidationException>(() => f.Service.SaveAsync(null, wrongSingle, Ct));
        var wrongMulti = Request(ChallengeTypeCodes.QcmMultiple);
        wrongMulti.IdQCMQuestion = 7;
        await Assert.ThrowsAsync<ApiValidationException>(() => f.Service.SaveAsync(null, wrongMulti, Ct));
        var wrongTrueFalse = Request(ChallengeTypeCodes.TrueFalse);
        wrongTrueFalse.IdQCMQuestion = 9;
        await Assert.ThrowsAsync<ApiValidationException>(() => f.Service.SaveAsync(null, wrongTrueFalse, Ct));
    }

    [Fact]
    public async Task VideoRequiresMatchingVideoAssociationAndValidInterval()
    {
        await using var f = new Fixture();
        await f.InitializeAsync();
        var request = Request(ChallengeTypeCodes.VideoExtract);
        request.IdMedia = 11;
        await Assert.ThrowsAsync<ApiValidationException>(() => f.Service.SaveAsync(null, request, Ct));
        request.IdMedia = 10;
        request.IdQuestionAnswer = null;
        request.IdQCMQuestion = 7;
        await Assert.ThrowsAsync<ApiValidationException>(() => f.Service.SaveAsync(null, request, Ct));
        request.IdQuestionAnswer = 8;
        request.IdQCMQuestion = null;
        request.Video!.EndSeconds = 0;
        await Assert.ThrowsAsync<ApiValidationException>(() => f.Service.SaveAsync(null, request, Ct));
    }

    [Fact]
    public async Task OptimisticRevisionAndTypeAreImmutable()
    {
        await using var f = new Fixture();
        await f.InitializeAsync();
        var request = Request(ChallengeTypeCodes.Estimation);
        var created = await f.Service.SaveAsync(null, request, Ct);
        request.ExpectedRevision = 1;
        request.Name = "Edited";
        var edited = await f.Service.SaveAsync(created.Challenge.Id, request, Ct);
        Assert.Equal(2L, edited.Challenge.Revision);
        await Assert.ThrowsAsync<ApiConflictException>(() => f.Service.SaveAsync(created.Challenge.Id, request, Ct));
        var wrong = Request(ChallengeTypeCodes.QuestionAnswer);
        wrong.ExpectedRevision = 2;
        await Assert.ThrowsAsync<ApiConflictException>(() => f.Service.SaveAsync(created.Challenge.Id, wrong, Ct));
    }

    [Fact]
    public async Task SearchFiltersAndPagesWithoutDuplicatingModes()
    {
        await using var f = new Fixture();
        await f.InitializeAsync();
        Assert.Equal(8, (await f.Service.GetTypesAsync(Ct)).Count);
        var request = Request(ChallengeTypeCodes.QuestionAnswer);
        request.Name = "Alpha";
        var a = await f.Service.SaveAsync(null, request, Ct);
        request.Name = "Beta";
        await f.Service.SaveAsync(null, request, Ct);
        request.Name = "Gamma";
        request.IsArchived = true;
        await f.Service.SaveAsync(null, request, Ct);
        var page = await f.Service.SearchAsync(new ChallengeSearchQuery
        {
            ModeTag = GameModeTags.Rush, PageSize = 1, Page = 2
        }, Ct);
        Assert.Equal(2L, page.TotalCount);
        Assert.Equal("Beta", Assert.Single(page.Items).Name);
        var archived = await f.Service.SearchAsync(new ChallengeSearchQuery { Status = "archived" }, Ct);
        Assert.Equal("Gamma", Assert.Single(archived.Items).Name);
        var alpha = await f.Service.SearchAsync(new ChallengeSearchQuery { Text = "Alp" }, Ct);
        Assert.Equal(a.Challenge.Id, Assert.Single(alpha.Items).Id);
        await Assert.ThrowsAsync<ApiValidationException>(() =>
            f.Service.SearchAsync(new ChallengeSearchQuery { PageSize = 101 }, Ct));
    }

    [Fact]
    public async Task LegacyQuestionEditCannotBreakActiveVideo()
    {
        await using var f = new Fixture();
        await f.InitializeAsync();
        var request = Request(ChallengeTypeCodes.VideoExtract);
        var created = await f.Service.SaveAsync(null, request, Ct);
        var input = new SaveQuestionAnswerRequest { Question = "Studio modifié ?", Answer = "Sunrise", IdCategory = 1 };
        await Assert.ThrowsAsync<ApiConflictException>(() => f.Questions.SaveAsync(8, input, "test", Ct));

        // Replacing identical links is still allowed: the challenge stores the
        // stable media ID, not the ephemeral MediaQuizz association ID.
        input.Medias.Add(new SaveMediaAssociationRequest { IdMedia = 10, TypeDisplay = "DuringQuestion" });
        Assert.Equal(8L, await f.Questions.SaveAsync(8, input, "test", Ct));
        request.ExpectedRevision = created.Challenge.Revision;
        request.IsArchived = true;
        await f.Service.SaveAsync(created.Challenge.Id, request, Ct);
        input.Medias.Clear();
        Assert.Equal(8L, await f.Questions.SaveAsync(8, input, "test", Ct));
        request.ExpectedRevision = 2;
        request.IsArchived = false;
        await Assert.ThrowsAsync<ApiValidationException>(() => f.Service.SaveAsync(created.Challenge.Id, request, Ct));
    }

    [Fact]
    public async Task LegacyQcmEditAndDeletionProtectReferencedChallenge()
    {
        await using var f = new Fixture();
        await f.InitializeAsync();
        await f.Service.SaveAsync(null, Request(ChallengeTypeCodes.TrueFalse), Ct);
        var input = new SaveQcmRequest
        {
            Question = "QCM modifié", IdCategory = 1,
            Answers = [new() { Answer = "A", IsTrue = true }, new() { Answer = "B", IsTrue = true }]
        };
        await Assert.ThrowsAsync<ApiConflictException>(() => f.Qcms.SaveAsync(7, input, "test", Ct));
        Assert.False((await f.Qcms.GetByIdAsync(7, Ct))!.Answers[1].IsTrue);
        await Assert.ThrowsAsync<ApiConflictException>(() => f.Qcms.DeleteAsync(7, Ct));
    }

    [Fact]
    public async Task AuditFailureRollsBackChallengeAndModes()
    {
        await using var f = new Fixture();
        await f.InitializeAsync();
        await using (var db = f.Open())
        {
            await db.OpenAsync();
            await db.ExecuteAsync("""
                CREATE TRIGGER reject_challenge_audit BEFORE INSERT ON AuditEvents
                WHEN NEW.EntityType='Challenge' BEGIN SELECT RAISE(ABORT,'test'); END;
                """);
        }
        await Assert.ThrowsAsync<ApiConflictException>(() => f.Service.SaveAsync(null, Request(ChallengeTypeCodes.QuestionAnswer), Ct));
        await using var verify = f.Open();
        await verify.OpenAsync();
        Assert.Equal(0L, await verify.ExecuteScalarAsync<long>("SELECT count(*) FROM Challenges"));
        Assert.Equal(0L, await verify.ExecuteScalarAsync<long>("SELECT count(*) FROM ChallengeModes"));
        Assert.Equal(1L, await verify.ExecuteScalarAsync<long>("SELECT count(*) FROM AuditEvents"));
    }
}
