using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using TrustGraph.Native;

namespace TrustGraph.UnitTests;

public sealed class NativeInteropTests
{
    private static readonly GraphCapacity Capacity = new(MaxEdges: 1000, MaxAccounts: 100, MemoryBudgetBytes: 1 << 20);

    [Fact]
    public void The_built_library_passes_the_version_and_layout_check() => AbiCheck.VerifyLibrary();

    [Fact]
    public void The_member_table_lists_what_the_header_asserts_in_the_same_order()
    {
        var header = File.ReadAllText(RepositoryFile("engine/include/trustgraph/tg.h"));
        var asserted = Regex.Matches(header, @"TG_AT\((tg_\w+), (\w+), (\d+)\);")
            .Select(m => ($"{m.Groups[1].Value}.{m.Groups[2].Value}", uint.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture)))
            .ToList();
        var structs = Regex.Matches(header, @"TG_ASSERT_SIZE\((tg_\w+), \d+\);").Select(m => m.Groups[1].Value).ToList();

        Assert.Equal(structs, AbiCheck.Mirrors.Select(m => m.Type.Name));
        Assert.Equal(asserted, AbiCheck.Describe(AbiCheck.Mirrors).Where(v => !v.Name.StartsWith("sizeof", StringComparison.Ordinal)));
    }

    [Fact]
    public void No_mirror_has_a_member_the_table_leaves_out()
    {
        foreach (var (type, members) in AbiCheck.Mirrors.Where(m => m.Type.Name != "tg_id"))
        {
            var declared = type.GetFields(BindingFlags.Instance | BindingFlags.Public).Select(f => f.Name);
            Assert.Equal(members.Order(StringComparer.Ordinal), declared.Order(StringComparer.Ordinal));
        }
    }

    [Fact]
    public void The_mirrors_give_the_125_values_the_contract_counts()
    {
        Assert.Equal(18, AbiCheck.Mirrors.Count);
        Assert.Equal(125, AbiCheck.Describe(AbiCheck.Mirrors).Count);
    }

    [Theory]
    [InlineData(0x0001_0000u)] // 1.0: the full interface, which this build was not written against
    [InlineData(0x0000_0002u)]
    [InlineData(0x0000_0000u)]
    public void Any_other_version_is_refused(uint version)
    {
        var error = Assert.Throws<AbiMismatchException>(() => AbiCheck.VerifyVersion(version));
        Assert.Contains("requires exactly 0.1", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Two_members_of_one_size_that_swap_places_are_caught_and_named()
    {
        var reported = AbiCheck.Describe(AbiCheck.Mirrors).Select(v => v.Value).ToList();

        var error = Assert.Throws<AbiMismatchException>(
            () => AbiCheck.VerifyLayout(reported, Replace<Swapped.tg_stats>("tg_stats")));

        Assert.Contains("tg_stats.edge_count", error.Message, StringComparison.Ordinal);
        Assert.Contains("the library says 8, .NET has 16", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_mismatched_size_is_named_with_its_struct()
    {
        var reported = AbiCheck.Describe(AbiCheck.Mirrors).Select(v => v.Value).ToList();

        var error = Assert.Throws<AbiMismatchException>(
            () => AbiCheck.VerifyLayout(reported, Replace<Longer.tg_path>("tg_path")));

        Assert.Contains("sizeof(tg_path)", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_report_with_a_value_missing_is_refused()
    {
        var reported = AbiCheck.Describe(AbiCheck.Mirrors).Select(v => v.Value).SkipLast(1).ToList();

        Assert.Throws<AbiMismatchException>(() => AbiCheck.VerifyLayout(reported, AbiCheck.Mirrors));
    }

    [Fact]
    public void An_empty_graph_reports_no_contents_through_native_code()
    {
        using var engine = GraphEngine.Create(Capacity);

        var stats = engine.GetStats();

        Assert.Equal(0UL, stats.Edges);
        Assert.Equal(0UL, stats.Accounts);
        Assert.Equal(0UL, stats.Intervals);
        Assert.False(stats.Poisoned);
        Assert.InRange(stats.MemoryBytes, 1UL, Capacity.MemoryBudgetBytes);
    }

    [Fact]
    public void A_native_refusal_arrives_with_its_status_and_message()
    {
        var error = Assert.Throws<EngineException>(() => GraphEngine.Create(Capacity with { MaxEdges = 0 }));

        Assert.Equal(1, error.Status); // TG_INVALID_ARGUMENT
        Assert.Contains("capacity", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_disposed_graph_cannot_be_used()
    {
        var engine = GraphEngine.Create(Capacity);
        engine.Dispose();

        Assert.Throws<ObjectDisposedException>(() => engine.GetStats());
    }

    [Fact]
    public async Task Statistics_may_be_read_while_the_graph_is_disposed_elsewhere()
    {
        var engine = GraphEngine.Create(Capacity);
        var readers = Enumerable.Range(0, 4).Select(_ => Task.Run(() =>
        {
            try
            {
                while (true)
                {
                    Assert.Equal(0UL, engine.GetStats().Edges);
                }
            }
            catch (ObjectDisposedException)
            {
                // The handle refuses calls once disposed; a call already running keeps the graph alive.
            }
        })).ToArray();

        await Task.Delay(50, TestContext.Current.CancellationToken);
        engine.Dispose();

        await Task.WhenAll(readers);
    }

    private static List<AbiCheck.Mirror> Replace<T>(string name)
        where T : unmanaged =>
        AbiCheck.Mirrors.Select(m => m.Type.Name == name ? m with { Type = typeof(T) } : m).ToList();

    private static string RepositoryFile(string path)
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var candidate = Path.Combine(directory.FullName, path);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new FileNotFoundException($"{path} is not above {AppContext.BaseDirectory}.");
    }

#pragma warning disable CA1707, IDE1006, CS0649, CS0169
    private static class Swapped
    {
        [StructLayout(LayoutKind.Sequential)]
        internal struct tg_stats
        {
            public uint struct_size, struct_version;
            public ulong account_count, edge_count, interval_count, memory_bytes;
            public uint poisoned, reserved0;
        }
    }

    private static class Longer
    {
        [StructLayout(LayoutKind.Sequential)]
        internal struct tg_path
        {
            public ulong first_step;
            public ulong length, reserved0;
        }
    }
}
