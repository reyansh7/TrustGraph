using System.Runtime.InteropServices;

#pragma warning disable IDE1006 // C names

namespace TrustGraph.Native;

// Resolved by the runtime as libtrustgraph.so beside the application.
internal static unsafe partial class NativeMethods
{
    private const string Library = "trustgraph";

    [LibraryImport(Library)]
    internal static partial uint tg_abi_version();

    [LibraryImport(Library)]
    internal static partial int tg_layout_info(uint* sizes, uint capacity, uint* count);

    [LibraryImport(Library)]
    internal static partial int tg_graph_create(in tg_graph_options options, out GraphHandle graph, ref tg_error error);

    [LibraryImport(Library)]
    internal static partial void tg_graph_destroy(IntPtr graph);

    [LibraryImport(Library)]
    internal static partial int tg_graph_stats(GraphHandle graph, ref tg_stats stats, ref tg_error error);
}
