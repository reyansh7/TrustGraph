using System.Diagnostics;
using Npgsql;

namespace TrustGraph.IntegrationTests;

/// <summary>Runs the built command line program as a deployment does: environment variables and secret files.</summary>
public sealed class CliTests(PostgresFixture postgres)
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Migrate_creates_the_schema_and_logins_that_work_with_the_given_passwords()
    {
        var database = await postgres.CreateDatabaseAsync();
        using var secrets = new SecretFiles();
        var environment = Environment(database, secrets);

        var (exitCode, output) = await RunAsync(environment, "migrate");

        Assert.True(exitCode == 0, output);
        await PostgresFixture.ExecuteAsync(database.As("tg_api_login", "test-only-api"), "SELECT epoch FROM platform_state");
        await PostgresFixture.ExecuteAsync(database.As("tg_graph_login", "test-only-graph"), "SELECT version FROM stream_heads");
        Assert.DoesNotContain("test-only", output, StringComparison.Ordinal);

        // The server stores a verifier and never received the password itself.
        var stored = await database.QueryAsync("SELECT rolpassword FROM pg_authid WHERE rolname = 'tg_api_login'");
        Assert.StartsWith("SCRAM-SHA-256$4096:", Assert.Single(stored), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("TG_DATABASE")]
    [InlineData("TG_DATABASE_PASSWORD_FILE")]
    [InlineData("TG_API_PASSWORD_FILE")]
    [InlineData("TG_GRAPH_PASSWORD_FILE")]
    public async Task A_missing_setting_stops_the_command_and_is_named(string name)
    {
        var database = await postgres.CreateDatabaseAsync();
        using var secrets = new SecretFiles();
        var environment = Environment(database, secrets);
        environment.Remove(name);

        var (exitCode, output) = await RunAsync(environment, "migrate");

        Assert.Equal(1, exitCode);
        Assert.Contains(name, output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("", "empty")]
    [InlineData("caf\u00e9-password", "ASCII")]
    public async Task An_unusable_secret_stops_the_command(string value, string expected)
    {
        var database = await postgres.CreateDatabaseAsync();
        using var secrets = new SecretFiles();
        var environment = Environment(database, secrets);
        environment["TG_API_PASSWORD_FILE"] = secrets.Write("bad", value);

        var (exitCode, output) = await RunAsync(environment, "migrate");

        Assert.Equal(1, exitCode);
        Assert.Contains(expected, output, StringComparison.Ordinal);
        Assert.DoesNotContain("password\n", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_password_in_the_connection_setting_is_refused()
    {
        var database = await postgres.CreateDatabaseAsync();
        using var secrets = new SecretFiles();
        var environment = Environment(database, secrets);
        environment["TG_DATABASE"] += ";Password=in-the-environment";

        var (exitCode, output) = await RunAsync(environment, "migrate");

        Assert.Equal(1, exitCode);
        Assert.Contains("TG_DATABASE_PASSWORD_FILE", output, StringComparison.Ordinal);
        Assert.DoesNotContain("in-the-environment", output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData]
    [InlineData("drop")]
    public async Task An_unknown_command_is_a_usage_error(params string[] arguments)
    {
        var (exitCode, output) = await RunAsync([], arguments);

        Assert.Equal(2, exitCode);
        Assert.Contains("migrate", output, StringComparison.Ordinal);
    }

    private static Dictionary<string, string> Environment(TestDatabase database, SecretFiles secrets)
    {
        var connection = new NpgsqlConnectionStringBuilder(database.Migrator);
        var password = connection.Password!;
        connection.Remove("Password");
        return new Dictionary<string, string>
        {
            ["TG_DATABASE"] = connection.ConnectionString,
            // A trailing newline, as an editor or `echo` leaves it, is not part of the secret.
            ["TG_DATABASE_PASSWORD_FILE"] = secrets.Write("migrator", password + "\n"),
            ["TG_API_PASSWORD_FILE"] = secrets.Write("api", "test-only-api\n"),
            ["TG_GRAPH_PASSWORD_FILE"] = secrets.Write("graph", "test-only-graph"),
        };
    }

    private static async Task<(int ExitCode, string Output)> RunAsync(Dictionary<string, string> environment, params string[] arguments)
    {
        var start = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true };
        start.ArgumentList.Add(Path.Combine(TestEnvironment.OutputOf("TrustGraph.Cli"), "TrustGraph.Cli.dll"));
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        foreach (var name in start.Environment.Keys.Where(k => k.StartsWith("TG_", StringComparison.Ordinal)).ToList())
        {
            start.Environment.Remove(name);
        }

        foreach (var (name, value) in environment)
        {
            start.Environment[name] = value;
        }

        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync(Cancel);
        var error = process.StandardError.ReadToEndAsync(Cancel);
        await process.WaitForExitAsync(Cancel);
        return (process.ExitCode, await output + await error);
    }
}
