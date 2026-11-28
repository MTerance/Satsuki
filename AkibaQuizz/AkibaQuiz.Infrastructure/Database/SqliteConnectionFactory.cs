
using Microsoft.Data.Sqlite;

namespace AkibaQuiz.Infrastructure.Database;

public sealed class SqliteConnectionFactory
{
    private readonly string connectionString;

    private readonly string readOnlyConnectionString;

    public SqliteConnectionFactory(string databasePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(
            databasePath
        );

        var fullPath = Path.GetFullPath(databasePath);

        if (!File.Exists(fullPath))
        {
            throw new FileNotFoundException(
                "Database file not found.",
                fullPath
            );
        }

        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = fullPath,

            Mode = SqliteOpenMode.ReadWrite,

            Cache = SqliteCacheMode.Shared,

            DefaultTimeout = 30,

            ForeignKeys = true
        };

        connectionString = builder.ToString();

        var readOnlyBuilder =
            new SqliteConnectionStringBuilder
            {
                DataSource = fullPath,

                Mode = SqliteOpenMode.ReadOnly,

                Cache = SqliteCacheMode.Private,

                DefaultTimeout = 2,

                ForeignKeys = true,

                Pooling = false
            };

        readOnlyConnectionString =
            readOnlyBuilder.ToString();
    }

    public Task<SqliteConnection> OpenAsync(
        CancellationToken ct = default)
    {
        return OpenConnectionAsync(
            connectionString,
            ct
        );
    }

    public Task<SqliteConnection> OpenReadOnlyAsync(
        CancellationToken ct = default)
    {
        return OpenConnectionAsync(
            readOnlyConnectionString,
            ct
        );
    }

    private static async Task<SqliteConnection>
        OpenConnectionAsync(
            string connectionString,
            CancellationToken ct)
    {
        var connection =
            new SqliteConnection(connectionString);

        try
        {
            await connection.OpenAsync(ct);

            return connection;
        }
        catch
        {
            await connection.DisposeAsync();

            throw;
        }
    }
}
