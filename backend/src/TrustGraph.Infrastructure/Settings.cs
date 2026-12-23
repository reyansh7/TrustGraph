using Npgsql;

namespace TrustGraph.Infrastructure;

/// <summary>A setting is missing or unusable. The message names it and never repeats a secret.</summary>
public sealed class ConfigurationException : Exception
{
    public ConfigurationException()
    {
    }

    public ConfigurationException(string message)
        : base(message)
    {
    }

    public ConfigurationException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>
/// How every service reads its settings: plain values by name, secrets from the file that NAME_FILE points to,
/// so that a secret never sits in an environment variable or on a command line.
/// </summary>
public static class Settings
{
    public static string Required(Func<string, string?> read, string name)
    {
        ArgumentNullException.ThrowIfNull(read);
        var value = read(name);
        return string.IsNullOrWhiteSpace(value) ? throw new ConfigurationException($"{name} is not set.") : value;
    }

    public static string Secret(Func<string, string?> read, string name)
    {
        var variable = name + "_FILE";
        var path = Required(read, variable);
        string value;
        try
        {
            value = File.ReadAllText(path).TrimEnd('\r', '\n');
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new ConfigurationException($"{variable}: the file {path} cannot be read.", error);
        }

        if (value.Length == 0)
        {
            throw new ConfigurationException($"{variable}: the secret is empty.");
        }

        // Generated secrets are ASCII. Anything else would depend on how each reader normalises it.
        return value.All(c => c is >= ' ' and <= '~')
            ? value
            : throw new ConfigurationException($"{variable}: the secret must be printable ASCII on one line.");
    }

    /// <summary>TG_DATABASE (without a password) together with TG_DATABASE_PASSWORD_FILE.</summary>
    public static string DatabaseConnection(Func<string, string?> read)
    {
        var setting = Required(read, "TG_DATABASE");
        NpgsqlConnectionStringBuilder connection;
        try
        {
            connection = new NpgsqlConnectionStringBuilder(setting);
        }
        catch (ArgumentException)
        {
            // Its message can quote the value, so it is not passed on.
            throw new ConfigurationException("TG_DATABASE is not a valid connection string.");
        }

        if (!string.IsNullOrEmpty(connection.Password))
        {
            throw new ConfigurationException("TG_DATABASE must not hold a password: use TG_DATABASE_PASSWORD_FILE.");
        }

        connection.Password = Secret(read, "TG_DATABASE_PASSWORD");
        return connection.ConnectionString;
    }
}
