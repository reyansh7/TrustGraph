using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace TrustGraph.Infrastructure;

/// <summary>The passwords of the two logins the services connect with.</summary>
public sealed record ServicePasswords(string Api, string Graph);

/// <summary>What the one-shot `migrate` command does, with a role that may create tables and roles.</summary>
public static class DatabaseMigrator
{
    private const int Iterations = 4096; // PostgreSQL's own default for SCRAM-SHA-256

    public static async Task MigrateAsync(string connectionString, ServicePasswords passwords, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(passwords);
        var options = new DbContextOptionsBuilder<TrustGraphDbContext>().UseNpgsql(connectionString).Options;
        await using (var context = new TrustGraphDbContext(options))
        {
            await context.Database.MigrateAsync(cancellationToken);
        }

        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await SetLoginAsync(connection, "tg_api_login", "tg_api", passwords.Api, cancellationToken);
        await SetLoginAsync(connection, "tg_graph_login", "tg_graph", passwords.Graph, cancellationToken);
        await RestrictConnectionsAsync(connection, cancellationToken);
    }

    // PostgreSQL lets every login connect to a new database. Only the services, and its owner, need to.
    private static async Task RestrictConnectionsAsync(NpgsqlConnection connection, CancellationToken cancellationToken)
    {
        const string sql = """
            DO $$ BEGIN
              EXECUTE format('REVOKE CONNECT, TEMPORARY ON DATABASE %I FROM PUBLIC', current_database());
              EXECUTE format('GRANT CONNECT ON DATABASE %I TO tg_api, tg_graph', current_database());
              -- A role that does not own the database is only warned that nothing was revoked.
              IF has_database_privilege('public', current_database(), 'CONNECT') THEN
                RAISE EXCEPTION 'other logins can still connect: the migrating role must own the database';
              END IF;
            END $$
            """;
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    // A login is a member of a role that holds the grants, so a password can change without touching them.
    private static async Task SetLoginAsync(
        NpgsqlConnection connection, string login, string role, string password, CancellationToken cancellationToken)
    {
        // Role statements take no parameters. The names are constants and the verifier is base64 and punctuation.
        var sql = $"""
            DO $$ BEGIN
              IF NOT EXISTS (SELECT FROM pg_roles WHERE rolname = '{login}') THEN CREATE ROLE {login}; END IF;
            END $$;
            ALTER ROLE {login} WITH LOGIN PASSWORD '{Verifier(password)}';
            GRANT {role} TO {login};
            """;
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    // The SCRAM-SHA-256 verifier PostgreSQL would store (RFC 5802), computed here so that the password
    // never travels in a statement, and so never reaches the server's log.
    private static string Verifier(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var salted = Rfc2898DeriveBytes.Pbkdf2(Encoding.ASCII.GetBytes(password), salt, Iterations, HashAlgorithmName.SHA256, 32);
        var storedKey = SHA256.HashData(HMACSHA256.HashData(salted, "Client Key"u8.ToArray()));
        var serverKey = HMACSHA256.HashData(salted, "Server Key"u8.ToArray());
        return $"SCRAM-SHA-256${Iterations}:{Convert.ToBase64String(salt)}"
            + $"${Convert.ToBase64String(storedKey)}:{Convert.ToBase64String(serverKey)}";
    }
}
