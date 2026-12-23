using System.Globalization;
using TrustGraph.Infrastructure;

namespace TrustGraph.GraphWorker;

/// <summary>Everything the worker is configured with, read and checked before it listens.</summary>
internal sealed record WorkerSettings(string DatabaseConnection, ServiceTokens Tokens, int GrpcPort, int HealthPort)
{
    public static WorkerSettings Read(Func<string, string?> read)
    {
        var previous = read("TG_SERVICE_TOKEN_PREVIOUS_FILE") is null ? null : Settings.Secret(read, "TG_SERVICE_TOKEN_PREVIOUS");
        return new WorkerSettings(
            Settings.DatabaseConnection(read),
            new ServiceTokens(Settings.Secret(read, "TG_SERVICE_TOKEN"), previous),
            Port(read, "TG_GRPC_PORT", 8081),
            Port(read, "TG_HEALTH_PORT", 8080));
    }

    private static int Port(Func<string, string?> read, string name, int fallback)
    {
        var value = read(name);
        if (string.IsNullOrEmpty(value))
        {
            return fallback;
        }

        return int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var port) && port is > 0 and <= 65535
            ? port
            : throw new ConfigurationException($"{name} is not a port number.");
    }
}
