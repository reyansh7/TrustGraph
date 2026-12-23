using Microsoft.EntityFrameworkCore;
using Npgsql;
using TrustGraph.Infrastructure;

[assembly: AssemblyFixture(typeof(TrustGraph.IntegrationTests.PostgresFixture))]

namespace TrustGraph.IntegrationTests;

/// <summary>
/// A real PostgreSQL server, named by TG_TEST_POSTGRES as a superuser. Its absence is a failure, never a skip.
/// Migrations run as a role that is not a superuser, as they do in a deployment.
/// </summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    private const string Migrator = "tg_test_migrator";
    private const string MigratorPassword = "test-only-migrator";

    private readonly List<string> _databases = [];
    private string _superuser = "";

    public async ValueTask InitializeAsync()
    {
        _superuser = Environment.GetEnvironmentVariable("TG_TEST_POSTGRES")
            ?? throw new InvalidOperationException(
                "Set TG_TEST_POSTGRES to a superuser connection string, or run deploy/compose/backend-test.yml.");

        await ExecuteAsync(_superuser, $"""
            DO $$ BEGIN
              IF NOT EXISTS (SELECT FROM pg_roles WHERE rolname = '{Migrator}') THEN
                CREATE ROLE {Migrator} LOGIN CREATEROLE PASSWORD '{MigratorPassword}';
              END IF;
            END $$
            """);
    }

    public async ValueTask DisposeAsync()
    {
        NpgsqlConnection.ClearAllPools();
        foreach (var database in _databases)
        {
            await ExecuteAsync(_superuser, $"DROP DATABASE IF EXISTS {database} WITH (FORCE)");
        }
    }

    /// <summary>A new, empty database owned by the migrator.</summary>
    public async Task<TestDatabase> CreateDatabaseAsync()
    {
        var name = $"tg_test_{Guid.NewGuid():N}";
        await ExecuteAsync(_superuser, $"CREATE DATABASE {name} OWNER {Migrator}");
        _databases.Add(name);
        return new TestDatabase(
            As(_superuser, name, null, null),
            As(_superuser, name, Migrator, MigratorPassword));
    }

    private static string As(string connectionString, string database, string? user, string? password)
    {
        var builder = new NpgsqlConnectionStringBuilder(connectionString) { Database = database };
        if (user is not null)
        {
            builder.Username = user;
            builder.Password = password;
        }

        return builder.ConnectionString;
    }

    internal static async Task ExecuteAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }
}

public sealed record TestDatabase(string Superuser, string Migrator)
{
    public string As(string user, string password) =>
        new NpgsqlConnectionStringBuilder(Superuser) { Username = user, Password = password }.ConnectionString;

    /// <summary>A context for this database: as the migrator unless another login is given.</summary>
    public TrustGraphDbContext Context(string? connectionString = null) =>
        new(new DbContextOptionsBuilder<TrustGraphDbContext>().UseNpgsql(connectionString ?? Migrator).Options);

    public async Task<List<string>> QueryAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(Superuser);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync();
        var rows = new List<string>();
        while (await reader.ReadAsync())
        {
            rows.Add(reader.GetValue(0).ToString()!);
        }

        return rows;
    }
}
