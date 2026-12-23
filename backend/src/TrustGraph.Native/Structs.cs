// The 18 structs of engine/include/trustgraph/tg.h, in the order the header asserts their sizes.
// Names and member order are the C ones on purpose: AbiCheck reports a difference by these names, and
// compares them with what the library says at startup. All 18 are mirrored because that report is positional.
using System.Runtime.InteropServices;

#pragma warning disable CA1707, IDE1006, CS0649, CS0169, IDE0051 // C names; most structs are only measured in Phase 1.

namespace TrustGraph.Native;

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct tg_id
{
    public fixed byte bytes[16];
}

[StructLayout(LayoutKind.Sequential)]
internal struct tg_amount
{
    public ulong lo, hi;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct tg_error
{
    public uint struct_size, struct_version;
    public int code;
    public uint reserved0;
    public fixed byte message[240];
}

[StructLayout(LayoutKind.Sequential)]
internal struct tg_edge
{
    public tg_id transfer_id, source_id, destination_id, asset_id;
    public tg_amount amount;
    public long occurred_at_us;
    public ulong block_number;
    public uint transaction_index, log_index;
    public ulong chain_id;
    public uint flags, reserved0;
}

[StructLayout(LayoutKind.Sequential)]
internal struct tg_reversal
{
    public tg_id original_id, reversal_id;
}

[StructLayout(LayoutKind.Sequential)]
internal struct tg_interval
{
    public tg_id transfer_id;
    public uint stream_code, reserved0;
    public ulong from_version, to_version;
}

[StructLayout(LayoutKind.Sequential)]
internal struct tg_watermark
{
    public uint stream_code, reserved0;
    public ulong version;
}

[StructLayout(LayoutKind.Sequential)]
internal struct tg_node
{
    public tg_id account_id;
    public uint depth, component, flags, reserved0;
}

[StructLayout(LayoutKind.Sequential)]
internal struct tg_path
{
    public ulong first_step;
    public uint length, reserved0;
}

[StructLayout(LayoutKind.Sequential)]
internal struct tg_graph_options
{
    public uint struct_size, struct_version;
    public ulong max_edges, max_accounts, memory_budget_bytes;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct tg_batch
{
    public uint struct_size, struct_version, stream_code, reserved0;
    public ulong stream_version;
    public tg_edge* edges;
    public ulong edge_count;
    public tg_id* retracted;
    public ulong retracted_count;
    public tg_reversal* reversals;
    public ulong reversal_count;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct tg_load
{
    public uint struct_size, struct_version;
    public tg_edge* edges;
    public ulong edge_count;
    public tg_interval* intervals;
    public ulong interval_count;
    public tg_reversal* reversals;
    public ulong reversal_count;
    public tg_watermark* marks;
    public ulong mark_count;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct tg_view
{
    public uint struct_size, struct_version;
    public tg_watermark* marks;
    public ulong mark_count;
}

[StructLayout(LayoutKind.Sequential)]
internal struct tg_limits
{
    public uint struct_size, struct_version, max_hops, max_nodes, max_edges, max_paths;
    public ulong work_budget;
    public long timeout_us;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct tg_filter
{
    public uint struct_size, struct_version;
    public tg_id asset_id;
    public long from_us, to_us;
    public uint flags, direction;
    public tg_id* hubs;
    public ulong hub_count;
}

[StructLayout(LayoutKind.Sequential)]
internal struct tg_cycle_params
{
    public uint struct_size, struct_version, max_length, tolerance_bps;
    public long window_us;
}

[StructLayout(LayoutKind.Sequential)]
internal struct tg_summary
{
    public uint struct_size, struct_version;
    public ulong node_count, edge_count, path_count, path_step_count, interval_count, reversal_count;
    public uint truncated, limits_hit;
}

[StructLayout(LayoutKind.Sequential)]
internal struct tg_stats
{
    public uint struct_size, struct_version;
    public ulong edge_count, account_count, interval_count, memory_bytes;
    public uint poisoned, reserved0;
}
