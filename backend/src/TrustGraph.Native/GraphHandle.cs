using Microsoft.Win32.SafeHandles;

namespace TrustGraph.Native;

// Owns one tg_graph. The runtime keeps the handle alive while a native call uses it, so disposing on
// another thread cannot free the graph under that call, and a disposed handle is refused before the call.
internal sealed class GraphHandle : SafeHandleZeroOrMinusOneIsInvalid
{
    public GraphHandle()
        : base(ownsHandle: true)
    {
    }

    protected override bool ReleaseHandle()
    {
        NativeMethods.tg_graph_destroy(handle);
        return true;
    }
}
