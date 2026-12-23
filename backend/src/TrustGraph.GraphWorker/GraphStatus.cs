using System.Diagnostics;
using Grpc.Core;
using Microsoft.EntityFrameworkCore;
using TrustGraph.Contracts.V1;
using TrustGraph.Infrastructure;
using TrustGraph.Native;
using Stream = TrustGraph.Contracts.V1.Stream;

namespace TrustGraph.GraphWorker;

/// <summary>What the worker can say about itself: the database's stream heads and the native engine's figures.</summary>
internal sealed partial class GraphStatusReader(
    TrustGraphDbContext database, GraphEngine engine, ILogger<GraphStatusReader> logger)
{
    public async Task<GetStatusResponse> ReadAsync(CancellationToken cancellationToken)
    {
        // A native call on every request, so a status answer is evidence that the engine works.
        var graph = engine.GetStats();
        var trace = Activity.Current?.TraceId.ToString() ?? "none";
        LogEngine(logger, graph.Edges, graph.Accounts, graph.Intervals, graph.MemoryBytes, graph.Poisoned, trace);

        var epoch = await database.PlatformStates.Select(state => state.Epoch).SingleAsync(cancellationToken);
        var heads = await database.StreamHeads.AsNoTracking().ToListAsync(cancellationToken);

        var response = new GetStatusResponse { Epoch = checked((uint)epoch) };
        response.Streams.AddRange(heads
            .Select(head => new StreamStatus
            {
                Stream = Named(head.StreamId),
                // Nothing applies events until Phase 3, so only an empty stream is caught up.
                AppliedVersion = 0,
                HeadVersion = checked((ulong)head.Version),
            })
            .OrderBy(status => status.Stream));
        response.Ready = !graph.Poisoned && response.Streams.All(s => s.AppliedVersion >= s.HeadVersion);
        return response;
    }

    private static Stream Named(string streamId) => streamId switch
    {
        "ledger" => Stream.Ledger,
        "reference" => Stream.Reference,
        "chain:1" => Stream.Chain1,
        _ => throw new InvalidOperationException($"Unknown stream {streamId}."),
    };

    [LoggerMessage(Level = LogLevel.Information, Message =
        "Graph engine: {Edges} edges, {Accounts} accounts, {Intervals} intervals, {MemoryBytes} bytes, "
        + "poisoned {Poisoned}, trace {TraceId}")]
    private static partial void LogEngine(
        ILogger logger, ulong edges, ulong accounts, ulong intervals, ulong memoryBytes, bool poisoned, string traceId);
}

/// <summary>The gRPC service. Methods it does not override answer UNIMPLEMENTED.</summary>
internal sealed partial class GraphQueryService(GraphStatusReader reader, ILogger<GraphQueryService> logger)
    : GraphQuery.GraphQueryBase
{
    public override async Task<GetStatusResponse> GetStatus(GetStatusRequest request, ServerCallContext context)
    {
        try
        {
            return await reader.ReadAsync(context.CancellationToken);
        }
        catch (Exception error) when (!context.CancellationToken.IsCancellationRequested)
        {
            // The caller learns only that it should try elsewhere; the reason stays in this log.
            LogFailure(logger, error);
            throw new RpcException(new Status(StatusCode.Unavailable, "The graph is not available."));
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "The status request failed")]
    private static partial void LogFailure(ILogger logger, Exception error);
}
