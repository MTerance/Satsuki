using System.Data.Common;
using Microsoft.Data.Sqlite;
using OrchardCore.Data;
using OrchardCore.Modules;
using OrchardCore.Users.Indexes;
using YesSql;

namespace AkibaQuiz.Api.Accounts.Registration;

/// <summary>Read-only gate. The optional offline script installs matching SQLite indexes on a copy.</summary>
[Feature(RegistrationFeature.Id)]
public sealed class SqliteIdentityUniqueness(IDbConnectionAccessor accessor, ISession session)
{
    public static string IndexName(string table, string column) => "REG_B2_" + table + "_" + column;
    public static string Quote(string identifier) => "\"" + identifier.Replace("\"", "\"\"") + "\"";
    public static string ExpectedSql(string table, string column) =>
        $"CREATE UNIQUE INDEX {Quote(IndexName(table, column))} ON {Quote(table)} ({Quote(column)}) WHERE {Quote(column)} IS NOT NULL AND {Quote(column)} <> ''";

    public async Task<bool> IsReadyAsync(CancellationToken ct)
    {
        var configuration = session.Store.Configuration;
        var table = configuration.TablePrefix + configuration.TableNameConvention.GetIndexTable(typeof(UserIndex));
        await using var connection = accessor.CreateConnection();
        if (connection is not SqliteConnection) return false;
        await connection.OpenAsync(ct);
        foreach (var column in new[] { "NormalizedUserName", "NormalizedEmail" })
        {
            await using var cmd = connection.CreateCommand();
            cmd.CommandText = "SELECT sql FROM sqlite_master WHERE type='index' AND name=$n AND tbl_name=$t";
            Add(cmd, "$n", IndexName(table, column)); Add(cmd, "$t", table);
            if (await cmd.ExecuteScalarAsync(ct) is not string sql ||
                !string.Equals(sql, ExpectedSql(table, column), StringComparison.Ordinal))
                return false;
        }
        return true;
    }

    private static void Add(DbCommand cmd, string key, string value)
    {
        var p = cmd.CreateParameter(); p.ParameterName = key; p.Value = value; cmd.Parameters.Add(p);
    }
}
