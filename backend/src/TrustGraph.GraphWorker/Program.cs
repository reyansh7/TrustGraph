using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.EntityFrameworkCore;
using TrustGraph.GraphWorker;
using TrustGraph.Infrastructure;
using TrustGraph.Native;

// Phase 1 loads no edges. The capacity bounds what a later phase may load before the engine refuses.
var capacity = new GraphCapacity(MaxEdges: 1_000_000, MaxAccounts: 100_000, MemoryBudgetBytes: 700UL * 1024 * 1024);

WorkerSettings settings;
GraphEngine engine;
try
{
    settings = WorkerSettings.Read(Environment.GetEnvironmentVariable);
    // Checks the library's version and layout: a worker with the wrong library must not start at all.
    engine = GraphEngine.Create(capacity);
}
catch (Exception error) when (error is ConfigurationException or AbiMismatchException or EngineException or DllNotFoundException)
{
    Console.Error.WriteLine($"The graph worker cannot start: {error.Message}");
    return 1;
}

var builder = WebApplication.CreateBuilder(args);
builder.Logging.ClearProviders();
builder.Logging.AddJsonConsole();
builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning);
builder.Logging.AddFilter("Microsoft.EntityFrameworkCore", LogLevel.Warning);

builder.WebHost.ConfigureKestrel(kestrel =>
{
    // Cleartext gRPC needs a port that speaks only HTTP/2; health probes speak HTTP/1.1 on their own port.
    kestrel.ListenAnyIP(settings.GrpcPort, listen => listen.Protocols = HttpProtocols.Http2);
    kestrel.ListenAnyIP(settings.HealthPort, listen => listen.Protocols = HttpProtocols.Http1);
    kestrel.Limits.MaxRequestBodySize = 64 * 1024;
});

// A factory, so that the container disposes the engine when the process stops.
builder.Services.AddSingleton(_ => engine);
builder.Services.AddSingleton(settings.Tokens);
builder.Services.AddSingleton<ServiceTokenInterceptor>();
builder.Services.AddDbContext<TrustGraphDbContext>(options => options.UseNpgsql(settings.DatabaseConnection));
builder.Services.AddScoped<GraphStatusReader>();
builder.Services.AddGrpc(options =>
{
    options.Interceptors.Add<ServiceTokenInterceptor>();
    options.MaxReceiveMessageSize = 64 * 1024;
});

var app = builder.Build();
app.MapGrpcService<GraphQueryService>();

// Live: the process answers. It depends on nothing, so a database fault does not restart the worker.
app.MapGet("/health/live", () => Results.Ok());

// Ready: the engine answers, the database answers and the graph is caught up.
app.MapGet("/health/ready", async (GraphStatusReader reader, CancellationToken cancellationToken) =>
{
    try
    {
        var status = await reader.ReadAsync(cancellationToken);
        return status.Ready ? Results.Ok() : Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
    }
    catch (Exception error) when (!cancellationToken.IsCancellationRequested)
    {
        Log.NotReady(app.Logger, error);
        return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
    }
});

await app.RunAsync();
return 0;

internal static partial class Log
{
    [LoggerMessage(Level = LogLevel.Warning, Message = "Not ready")]
    public static partial void NotReady(ILogger logger, Exception error);
}
