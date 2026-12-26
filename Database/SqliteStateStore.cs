using Microsoft.Data.Sqlite;

namespace Jellyfin.Plugin.DuplicateFinder.Database;

/// <summary>
/// Stores the plugin's serialized state in SQLite. Media files are never opened by this class.
/// </summary>
public sealed class SqliteStateStore
{
    private readonly string _connectionString;

    public SqliteStateStore(string databasePath)
    {
        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Private,
            Pooling = false,
            DefaultTimeout = 5
        };
        _connectionString = builder.ToString();
        Initialize();
    }

    private void Initialize()
    {
        using var connection = new SqliteConnection(_connectionString);
        connection.Open();
        ConfigureConnection(connection);
        using var command = connection.CreateCommand();
        command.CommandText = """
            PRAGMA journal_mode=WAL;
            CREATE TABLE IF NOT EXISTS plugin_state (
                id INTEGER NOT NULL PRIMARY KEY CHECK (id = 1),
                schema_version INTEGER NOT NULL,
                payload TEXT NOT NULL,
                updated_utc TEXT NOT NULL
            );
            """;
        command.ExecuteNonQuery();
    }

    public string? Load()
    {
        using var connection = new SqliteConnection(_connectionString);
        connection.Open();
        ConfigureConnection(connection);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT payload FROM plugin_state WHERE id = 1;";
        return command.ExecuteScalar() as string;
    }

    public void Save(string payload)
    {
        ArgumentNullException.ThrowIfNull(payload);
        using var connection = new SqliteConnection(_connectionString);
        connection.Open();
        ConfigureConnection(connection);
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO plugin_state (id, schema_version, payload, updated_utc)
            VALUES (1, 1, $payload, $updated)
            ON CONFLICT(id) DO UPDATE SET
                schema_version = excluded.schema_version,
                payload = excluded.payload,
                updated_utc = excluded.updated_utc;
            """;
        command.Parameters.AddWithValue("$payload", payload);
        command.Parameters.AddWithValue("$updated", DateTime.UtcNow.ToString("O", System.Globalization.CultureInfo.InvariantCulture));
        command.ExecuteNonQuery();
        transaction.Commit();
    }

    private static void ConfigureConnection(SqliteConnection connection)
    {
        // Apply connection-local safety and durability settings to every connection.
        using var command = connection.CreateCommand();
        command.CommandText = """
            PRAGMA trusted_schema=OFF;
            PRAGMA foreign_keys=ON;
            PRAGMA secure_delete=ON;
            PRAGMA synchronous=FULL;
            PRAGMA busy_timeout=5000;
            """;
        command.ExecuteNonQuery();
    }
}
