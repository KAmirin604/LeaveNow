using Npgsql;
using Testcontainers.PostgreSql;

namespace LeaveNow.Tests;

/// <summary>
/// One throwaway Postgres container per test assembly (Testcontainers' reaper removes it when the run ends).
/// Every caller gets its own empty database on it, so parallel test classes never share state.
/// </summary>
public static class TestPostgres
{
    private static readonly Lazy<Task<PostgreSqlContainer>> Container = new(StartAsync);

    private static async Task<PostgreSqlContainer> StartAsync()
    {
        // Each API test host runs Hangfire workers that hold connections, and test classes run in parallel; 100 is too few.
        var container = new PostgreSqlBuilder("postgres:17.6-alpine").WithCommand("-c", "max_connections=300").Build();
        await container.StartAsync();
        return container;
    }

    /// <summary>Creates an empty database and returns its connection string.</summary>
    public static string CreateDatabase()
    {
        var serverConnectionString = Container.Value.GetAwaiter().GetResult().GetConnectionString();
        var database = $"test_{Guid.NewGuid():N}";
        Execute(serverConnectionString, $"CREATE DATABASE {database}");
        return new NpgsqlConnectionStringBuilder(serverConnectionString) { Database = database }.ConnectionString;
    }

    public static void DropDatabase(string connectionString)
    {
        var database = new NpgsqlConnectionStringBuilder(connectionString).Database;
        var serverConnectionString = Container.Value.GetAwaiter().GetResult().GetConnectionString();
        // FORCE ends connections still sitting in a pool (EF Core, Hangfire) instead of failing the drop.
        Execute(serverConnectionString, $"DROP DATABASE IF EXISTS {database} WITH (FORCE)");
    }

    private static void Execute(string connectionString, string sql)
    {
        using var connection = new NpgsqlConnection(connectionString);
        connection.Open();
        using var command = new NpgsqlCommand(sql, connection);
        command.ExecuteNonQuery();
    }
}
