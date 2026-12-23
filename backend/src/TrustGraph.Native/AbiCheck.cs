using System.Runtime.InteropServices;

namespace TrustGraph.Native;

/// <summary>The library cannot be used by this build of the application.</summary>
public sealed class AbiMismatchException : Exception
{
    public AbiMismatchException()
    {
    }

    public AbiMismatchException(string message)
        : base(message)
    {
    }

    public AbiMismatchException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>Compares the loaded engine library with what this assembly was written against.</summary>
public static unsafe class AbiCheck
{
    /// <summary>A partial library (ADR 0035): the caller requires exactly this version.</summary>
    internal const uint RequiredVersion = 1;

    // The member names of each struct in the order tg.h asserts their offsets. The library's report is
    // positional, so each number is matched to a .NET field by this name: matching by position would let two
    // members of one size swap places unnoticed. A test compares this table with the header.
    internal static readonly IReadOnlyList<Mirror> Mirrors =
    [
        Of<tg_id>(""),
        Of<tg_amount>("lo hi"),
        Of<tg_error>("struct_size struct_version code reserved0 message"),
        Of<tg_edge>("transfer_id source_id destination_id asset_id amount occurred_at_us block_number "
            + "transaction_index log_index chain_id flags reserved0"),
        Of<tg_reversal>("original_id reversal_id"),
        Of<tg_interval>("transfer_id stream_code reserved0 from_version to_version"),
        Of<tg_watermark>("stream_code reserved0 version"),
        Of<tg_node>("account_id depth component flags reserved0"),
        Of<tg_path>("first_step length reserved0"),
        Of<tg_graph_options>("struct_size struct_version max_edges max_accounts memory_budget_bytes"),
        Of<tg_batch>("struct_size struct_version stream_code reserved0 stream_version edges edge_count retracted "
            + "retracted_count reversals reversal_count"),
        Of<tg_load>("struct_size struct_version edges edge_count intervals interval_count reversals reversal_count "
            + "marks mark_count"),
        Of<tg_view>("struct_size struct_version marks mark_count"),
        Of<tg_limits>("struct_size struct_version max_hops max_nodes max_edges max_paths work_budget timeout_us"),
        Of<tg_filter>("struct_size struct_version asset_id from_us to_us flags direction hubs hub_count"),
        Of<tg_cycle_params>("struct_size struct_version max_length tolerance_bps window_us"),
        Of<tg_summary>("struct_size struct_version node_count edge_count path_count path_step_count interval_count "
            + "reversal_count truncated limits_hit"),
        Of<tg_stats>("struct_size struct_version edge_count account_count interval_count memory_bytes poisoned reserved0"),
    ];

    internal sealed record Mirror(Type Type, IReadOnlyList<string> Members);

    internal static Mirror Of<T>(string members)
        where T : unmanaged => new(typeof(T), members.Split(' ', StringSplitOptions.RemoveEmptyEntries));

    /// <summary>Throws <see cref="AbiMismatchException"/> unless version and layout are the expected ones.</summary>
    public static void VerifyLibrary()
    {
        // The version first: a library of another version may not even lay out its report the same way.
        VerifyVersion(NativeMethods.tg_abi_version());

        uint count = 0;
        _ = NativeMethods.tg_layout_info(null, 0, &count);
        var reported = new uint[count];
        fixed (uint* values = reported)
        {
            var status = NativeMethods.tg_layout_info(values, count, &count);
            if (status != 0)
            {
                throw new AbiMismatchException($"tg_layout_info failed with status {status}.");
            }
        }

        VerifyLayout(reported, Mirrors);
    }

    internal static void VerifyVersion(uint version)
    {
        if (version != RequiredVersion)
        {
            throw new AbiMismatchException(
                $"The engine library speaks ABI {version >> 16}.{version & 0xFFFF}; this build requires "
                + $"exactly {RequiredVersion >> 16}.{RequiredVersion & 0xFFFF}.");
        }
    }

    // The order of tg_layout_info: for each struct its size, then the offsets of its members.
    internal static void VerifyLayout(IReadOnlyList<uint> reported, IReadOnlyList<Mirror> mirrors)
    {
        var expected = Describe(mirrors);
        for (var i = 0; i < Math.Min(expected.Count, reported.Count); i++)
        {
            var (name, value) = expected[i];
            if (reported[i] != value)
            {
                throw new AbiMismatchException($"Layout differs at {name}: the library says {reported[i]}, .NET has {value}.");
            }
        }

        if (expected.Count != reported.Count)
        {
            throw new AbiMismatchException(
                $"Layout differs: the library reports {reported.Count} values, .NET has {expected.Count}.");
        }
    }

    internal static List<(string Name, uint Value)> Describe(IReadOnlyList<Mirror> mirrors)
    {
        var values = new List<(string, uint)>();
        foreach (var (type, members) in mirrors)
        {
            values.Add(($"sizeof({type.Name})", (uint)Marshal.SizeOf(type)));
            foreach (var member in members)
            {
                if (type.GetField(member) is null)
                {
                    throw new AbiMismatchException($"Layout differs: {type.Name} has no member {member} in .NET.");
                }

                values.Add(($"{type.Name}.{member}", (uint)Marshal.OffsetOf(type, member)));
            }
        }

        return values;
    }
}
