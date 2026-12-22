
using AkibaQuiz.Infrastructure.Database;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;

namespace AkibaQuiz.Api.Health;

public sealed class SqliteReadinessHealthCheck(
    SqliteConnectionFactory connectionFactory,
    ILogger<SqliteReadinessHealthCheck> logger)
    : IHealthCheck
{
    private static readonly Dictionary<string, string[]>
        RequiredSchema = new(
            StringComparer.OrdinalIgnoreCase)
        {
            ["PublishedGameVersions"] = ["GameId","Version","Name","ModeTag","GameRevision","SchemaVersion","SnapshotJson","SnapshotSha256","PublishedAtUtc","AssetCount","AssetBytes"],
            ["PublishedGameAssets"] = ["GameId","Version","AssetKey","Sha256"],
            ["PublishedAssetBlobs"] = ["Sha256","SizeBytes","Bytes"],
            ["BoardRuleDrafts"] = ["IdGame","GameRevision","IdBoard","BoardRevision","GameplayRevision","Revision","SchemaVersion","ConfigurationJson","UpdatedAtUtc"],
            ["BoardMechanics"] = ["Code","Kind","Type","Name","Description","Revision","IsArchived","SchemaVersion","ConfigurationJson","UpdatedAtUtc"],
            ["BoardMechanicRevisions"] = ["Code","Revision","AtUtc","ActorType","ActorId","SnapshotJson"],
            ["BoardGameplayDrafts"] = ["IdGame","IdBoard","BoardRevision","GameRevision","Revision","SchemaVersion","ConfigurationJson","UpdatedAtUtc"],
            ["BoardLayouts"] = ["Id","IdGeometry","Name","Revision","CreatedAtUtc","UpdatedAtUtc","DefaultDiameter","MinimumSpacing"],
            ["BoardLayoutCells"] = ["IdBoard","IdGeometry","CellId","SurfaceId","U","V","RotationDegrees","Label","Diameter","Role"],
            ["BoardLayoutLinks"] = ["IdBoard","IdGeometry","LinkId","FromCellId","ToCellId","Bidirectional"],
            ["BoardLayoutLinkSteps"] = ["IdBoard","IdGeometry","LinkId","Position","ConnectionId","Reverse"],
            ["BoardLayoutGrids"] = ["IdBoard","IdGeometry","SurfaceId","Snap","Step"],
            ["StageGeometryRevisions"] = ["Id","IdStage","IdCapture","ProfileId","VersionNumber","SurfaceRevision",
                "ExportedAtUtc","ImportedAtUtc","ManifestJson","SurfaceCount","ConnectionCount"],
            ["StageGeometrySurfaces"] = ["IdGeometry","SurfaceId","Name","Level","PlacementAllowed","TraversalAllowed"],
            ["StageGeometryConnections"] = ["IdGeometry","ConnectionId","Name","Kind","Bidirectional","FromSurfaceId","ToSurfaceId","FromU","FromV","ToU","ToV"],
            ["StageDecorations"] = ["Id", "StageId", "CreatedAtUtc"],
            ["StageMapImages"] = ["Sha256", "WidthPx", "HeightPx", "Png"],
            ["StageCaptures"] = ["Id", "IdStage", "VersionNumber", "CaptureRevision", "Name", "ScenePath",
                "ExportedAtUtc", "ImportedAtUtc", "ImageSha256", "SemanticSha256", "ManifestJson"],
            ["ChallengeTypes"] = ["Code", "Name", "Family"],
            ["ChallengeTypeModes"] = ["TypeCode", "IdGameMode"],
            ["Challenges"] = ["Id", "TypeCode", "Name", "Revision", "IsArchived",
                "IdQuestionAnswer", "IdQCMQuestion", "IdMedia", "BaseChallengeId",
                "SchemaVersion", "ConfigurationJson", "Author", "CreatedAtUtc", "UpdatedAtUtc"],
            ["ChallengeModes"] = ["IdChallenge", "TypeCode", "IdGameMode"],

            ["AuditEvents"] =
        [
            "Id",
            "OccurredAtUtc",
            "EntityType",
            "EntityId",
            "Action",
            "ActorType",
            "ActorId",
            "CorrelationId",
            "DetailsJson"
        ],

            ["Categories"] =
        [
            "Id",
            "Name"
        ],

            ["GameRounds"] =
        [
            "Id",
            "Position",
            "IdGame"
        ],

            ["Games"] =
        [
            "Id",
            "Name",
            "Author",
            "CreationDate"
        ],

            ["MediaQuizz"] =
        [
            "Id",
            "IdQCMQuestion",
            "IdMedia",
            "IdQuestionAnswer",
            "TypeDisplay"
        ],

            ["Medias"] =
        [
            "Id",
            "Filename",
            "IdTypeMedia"
        ],

            ["QCMAnswer"] =
        [
            "Id",
            "Answer"
        ],

            ["QCMQuestion"] =
        [
            "Id",
            "Question",
            "CreationDate",
            "LastUpdatedTDate",
            "Author",
            "IdCategory"
        ],

            ["QCMQuizz"] =
        [
            "Id",
            "IdQCMQuestion",
            "IdQCMAnswer",
            "IsTrue"
        ],

            ["QuestionsAnswers"] =
        [
            "Id",
            "Question",
            "Answer",
            "IdCategory",
            "CreationDate",
            "LastUpdateDate",
            "Author"
        ],

            ["RoundQuestions"] =
        [
            "Id",
            "Position",
            "IdGameRound",
            "IdQuestionAnswer",
            "IdQCMQuestion",
            "IdListQuestionsAnswers"
        ],

            ["TagQuizz"] =
        [
            "Id",
            "IdTag",
            "IdQuestionAnswer",
            "IdQCM"
        ],

            ["Tags"] =
        [
            "Id",
            "Name",
            "Color"
        ],

            ["TypeMedia"] =
        [
            "Id",
            "Name"
        ]
        };

    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            await using var connection =
                await connectionFactory.OpenReadOnlyAsync(
                    cancellationToken
                );

            var actualSchema = await ReadSchemaAsync(
                connection,
                cancellationToken
            );

            var anomalies = ValidateSchema(actualSchema);

            if (anomalies.Count > 0)
            {
                logger.LogWarning(
                    "SQLite readiness failed. " +
                    "Schema anomalies: {Anomalies}",
                    string.Join("; ", anomalies)
                );

                return HealthCheckResult.Unhealthy(
                    "SQLite schema is incomplete."
                );
            }

            return HealthCheckResult.Healthy(
                "SQLite is available."
            );
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (SqliteException exception)
        {
            logger.LogWarning(
                exception,
                "SQLite readiness check failed."
            );

            return HealthCheckResult.Unhealthy(
                "SQLite is unavailable."
            );
        }
        catch (Exception exception)
        {
            logger.LogError(
                exception,
                "Unexpected SQLite readiness failure."
            );

            return HealthCheckResult.Unhealthy(
                "Database readiness check failed."
            );
        }
    }

    private static async Task<
        Dictionary<string, HashSet<string>>>
        ReadSchemaAsync(
            SqliteConnection connection,
            CancellationToken cancellationToken)
    {
        var schema =
            new Dictionary<string, HashSet<string>>(
                StringComparer.OrdinalIgnoreCase
            );

        await using var command =
            connection.CreateCommand();

        command.CommandTimeout = 2;

        command.CommandText = """
            SELECT
                m.name AS TableName,
                p.name AS ColumnName
            FROM sqlite_master AS m
            CROSS JOIN pragma_table_info(m.name) AS p
            WHERE m.type = 'table'
              AND m.name NOT GLOB 'sqlite_*';
            """;

        await using var reader =
            await command.ExecuteReaderAsync(
                cancellationToken
            );

        while (await reader.ReadAsync(
            cancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();

            var tableName = reader.GetString(0);
            var columnName = reader.GetString(1);

            if (!schema.TryGetValue(
                tableName,
                out var columns))
            {
                columns = new HashSet<string>(
                    StringComparer.OrdinalIgnoreCase
                );

                schema.Add(tableName, columns);
            }

            columns.Add(columnName);
        }

        return schema;
    }

    private static List<string> ValidateSchema(
        Dictionary<string, HashSet<string>> actualSchema)
    {
        var anomalies = new List<string>();

        foreach (var requiredTable in RequiredSchema)
        {
            if (!actualSchema.TryGetValue(
                requiredTable.Key,
                out var actualColumns))
            {
                anomalies.Add(
                    $"Missing table: {requiredTable.Key}"
                );

                continue;
            }

            foreach (var requiredColumn
                in requiredTable.Value)
            {
                if (!actualColumns.Contains(
                    requiredColumn))
                {
                    anomalies.Add(
                        $"Missing column: " +
                        $"{requiredTable.Key}." +
                        $"{requiredColumn}"
                    );
                }
            }
        }

        return anomalies;
    }
}


