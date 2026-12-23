using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using Npgsql;

namespace TrustGraph.IntegrationTests;

/// <summary>Secret files in a private temporary directory, as a deployment mounts them.</summary>
internal sealed class SecretFiles : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("tg-secrets-");

    public string Write(string name, string value)
    {
        var path = Path.Combine(_directory.FullName, name);
        File.WriteAllText(path, value);
        return path;
    }

    public string WriteBytes(string name, byte[] value)
    {
        var path = Path.Combine(_directory.FullName, name);
        File.WriteAllBytes(path, value);
        return path;
    }

    public void Dispose() => _directory.Delete(recursive: true);
}

/// <summary>One service of the application, started as its own process.</summary>
internal sealed class ServiceProcess : IAsyncDisposable
{
    private readonly Process _process;
    private readonly ConcurrentQueue<string> _output = new();

    private ServiceProcess(Process process)
    {
        _process = process;
        process.OutputDataReceived += (_, line) => Keep(line.Data);
        process.ErrorDataReceived += (_, line) => Keep(line.Data);
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
    }

    public string Output => string.Join('\n', _output);

    public static ServiceProcess Start(string directory, string assembly, IReadOnlyDictionary<string, string> environment)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = directory,
        };
        start.ArgumentList.Add(Path.Combine(directory, assembly));
        foreach (var name in start.Environment.Keys.Where(k => k.StartsWith("TG_", StringComparison.Ordinal)).ToList())
        {
            start.Environment.Remove(name);
        }

        foreach (var (name, value) in environment)
        {
            start.Environment[name] = value;
        }

        return new ServiceProcess(Process.Start(start)!);
    }

    public async Task WaitUntilLiveAsync(int healthPort, CancellationToken cancellationToken)
    {
        using var client = new HttpClient();
        var waited = Stopwatch.StartNew();
        while (waited.Elapsed < TimeSpan.FromSeconds(60))
        {
            Assert.False(_process.HasExited, $"The service stopped while starting:\n{Output}");
            try
            {
                using var response = await client.GetAsync(new Uri($"http://127.0.0.1:{healthPort}/health/live"), cancellationToken);
                if (response.StatusCode == HttpStatusCode.OK)
                {
                    return;
                }
            }
            catch (HttpRequestException)
            {
                // Not listening yet.
            }

            await Task.Delay(100, cancellationToken);
        }

        Assert.Fail($"The service did not become live:\n{Output}");
    }

    public async Task<int> WaitForExitAsync(CancellationToken cancellationToken)
    {
        await _process.WaitForExitAsync(cancellationToken).WaitAsync(TimeSpan.FromSeconds(60), cancellationToken);
        return _process.ExitCode;
    }

    public async ValueTask DisposeAsync()
    {
        if (!_process.HasExited)
        {
            _process.Kill(entireProcessTree: true);
            await _process.WaitForExitAsync();
        }

        _process.Dispose();
    }

    private void Keep(string? line)
    {
        if (line is not null)
        {
            _output.Enqueue(line);
        }
    }
}

internal static class TestEnvironment
{
    public static string Token() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32));

    private static int _port = 20_000 + RandomNumberGenerator.GetInt32(8_000);

    // Each test gets its own port from below the range the system draws on for outgoing connections (32768 and up
    // on Linux): a port the system handed out could be taken again before the service had bound it.
    public static int FreePort()
    {
        while (true)
        {
            var port = Interlocked.Increment(ref _port);
            try
            {
                using var listener = new TcpListener(IPAddress.Any, port);
                listener.Start();
                return port;
            }
            catch (SocketException) when (port < 32_000)
            {
                // Taken: try the next.
            }
        }
    }

    /// <summary>TG_DATABASE and its password file for one login.</summary>
    public static void AddDatabase(Dictionary<string, string> environment, SecretFiles secrets, string connectionString)
    {
        var connection = new NpgsqlConnectionStringBuilder(connectionString);
        var password = connection.Password!;
        connection.Remove("Password");
        environment["TG_DATABASE"] = connection.ConnectionString;
        environment["TG_DATABASE_PASSWORD_FILE"] = secrets.Write($"db-{Guid.NewGuid():N}", password);
    }

    /// <summary>
    /// The build output of one service. Each runs from its own, with its own dependency list, as it is deployed:
    /// the test project's folder holds a mixture that no service would ever see.
    /// </summary>
    public static string OutputOf(string project)
    {
        // .../backend/tests/TrustGraph.IntegrationTests/bin/<configuration>/<framework>/
        var here = new DirectoryInfo(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar));
        var backend = here.Parent!.Parent!.Parent!.Parent!.Parent!.FullName;
        return Path.Combine(backend, "src", project, "bin", here.Parent.Name, here.Name);
    }

    /// <summary>A copy of the built graph worker in which the engine library fails every statistics call.</summary>
    public static string WithFaultyEngine()
    {
        var source = OutputOf("TrustGraph.GraphWorker");
        var faulty = Path.Combine(AppContext.BaseDirectory, "faulty", "libtrustgraph.so");
        Assert.True(File.Exists(faulty), $"{faulty} is missing: build the engine first (cmake --preset gcc).");

        var target = Directory.CreateTempSubdirectory("tg-faulty-").FullName;
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var copy = Path.Combine(target, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(file, copy);
        }

        File.Copy(faulty, Path.Combine(target, "libtrustgraph.so"), overwrite: true);
        return target;
    }
}
