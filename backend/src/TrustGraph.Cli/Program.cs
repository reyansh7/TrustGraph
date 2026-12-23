using Npgsql;
using TrustGraph.Infrastructure;

if (args is not ["migrate"])
{
    Console.Error.WriteLine("usage: TrustGraph.Cli migrate");
    return 2;
}

try
{
    // Every setting is read before anything is changed, so a missing one leaves the database as it was.
    Func<string, string?> read = Environment.GetEnvironmentVariable;
    var connection = Settings.DatabaseConnection(read);
    var passwords = new ServicePasswords(Settings.Secret(read, "TG_API_PASSWORD"), Settings.Secret(read, "TG_GRAPH_PASSWORD"));

    await DatabaseMigrator.MigrateAsync(connection, passwords, CancellationToken.None);
    Console.WriteLine("The database is at the newest schema and the service logins are set.");
    return 0;
}
catch (Exception error) when (error is ConfigurationException or NpgsqlException)
{
    Console.Error.WriteLine($"migrate failed: {error.Message}");
    return 1;
}
