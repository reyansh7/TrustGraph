using System.Text;

namespace TrustGraph.Native;

/// <summary>A function of the engine returned a status other than success.</summary>
public sealed class EngineException : Exception
{
    public EngineException()
    {
    }

    public EngineException(string message)
        : base(message)
    {
    }

    public EngineException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public EngineException(int status, string message)
        : base($"Engine status {status}: {message}")
    {
        Status = status;
    }

    public int Status { get; }
}

public sealed record GraphCapacity(ulong MaxEdges, ulong MaxAccounts, ulong MemoryBudgetBytes);

public sealed record GraphStats(ulong Edges, ulong Accounts, ulong Intervals, ulong MemoryBytes, bool Poisoned);

/// <summary>One graph held by the native engine. Reading statistics is safe from several threads.</summary>
public sealed unsafe class GraphEngine : IDisposable
{
    private readonly GraphHandle _graph;

    private GraphEngine(GraphHandle graph) => _graph = graph;

    /// <summary>Checks the library, then creates an empty graph.</summary>
    public static GraphEngine Create(GraphCapacity capacity)
    {
        ArgumentNullException.ThrowIfNull(capacity);
        AbiCheck.VerifyLibrary();

        var options = new tg_graph_options
        {
            struct_size = (uint)sizeof(tg_graph_options),
            struct_version = 1,
            max_edges = capacity.MaxEdges,
            max_accounts = capacity.MaxAccounts,
            memory_budget_bytes = capacity.MemoryBudgetBytes,
        };
        var error = NewError();
        var status = NativeMethods.tg_graph_create(options, out var graph, ref error);
        if (status != 0)
        {
            graph.Dispose();
            throw Failure(status, ref error);
        }

        return new GraphEngine(graph);
    }

    public GraphStats GetStats()
    {
        var stats = new tg_stats { struct_size = (uint)sizeof(tg_stats), struct_version = 1 };
        var error = NewError();
        var status = NativeMethods.tg_graph_stats(_graph, ref stats, ref error);
        if (status != 0)
        {
            throw Failure(status, ref error);
        }

        return new GraphStats(stats.edge_count, stats.account_count, stats.interval_count, stats.memory_bytes, stats.poisoned != 0);
    }

    public void Dispose() => _graph.Dispose();

    private static tg_error NewError() => new() { struct_size = (uint)sizeof(tg_error), struct_version = 1 };

    private static EngineException Failure(int status, ref tg_error error)
    {
        fixed (byte* message = error.message)
        {
            var bytes = new ReadOnlySpan<byte>(message, 240);
            var end = bytes.IndexOf((byte)0);
            return new EngineException(status, Encoding.UTF8.GetString(end < 0 ? bytes : bytes[..end]));
        }
    }
}
