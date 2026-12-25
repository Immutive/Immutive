using System.Runtime.CompilerServices;

namespace Selective;

internal static class Checks
{
    internal static readonly Header Common = new(1, "asset", 1.0, 1.00m);

    private static void Require(bool ok, [CallerArgumentExpression(nameof(ok))] string? rule = null)
    {
        if (!ok) throw new InvalidOperationException(rule);
    }

    internal static void Run()
    {
        foreach (var policy in Enum.GetValues<Policy>())
        foreach (var index in Enum.GetValues<IndexKind>())
        {
            Exact(policy, index);
            Concurrent(policy, index);
        }
        Boundaries();
        Admission();
        Require(!Collected().IsAliveAfterCollection());
        Console.WriteLine("PASS exact fields, collisions, ownership, scope, thresholds, phases, parallel, GC");
    }

    // All fields in the oracle are checked independently of the key and the table.
    internal static void Verify(Asset actual, Header expected, byte[] data)
    {
        var h = actual.Metadata;
        Require(h.Schema == expected.Schema && h.Name == expected.Name);
        Require(BitConverter.DoubleToInt64Bits(h.Scale) == BitConverter.DoubleToInt64Bits(expected.Scale));
        Require(decimal.GetBits(h.Cost).SequenceEqual(decimal.GetBits(expected.Cost)));
        Require(actual.Length == data.Length);
        for (int i = 0; i < data.Length; i++) Require(actual[i] == data[i]);
    }

    private static void Exact(Policy policy, IndexKind index)
    {
        var pool = new Store(policy, 0, index);
        var other = new Store(policy, 0, index);
        var zero = Common with { Scale = 0 };
        Header[] variants =
        [
            Common, Common with { Schema = 2 }, Common with { Name = null }, Common with { Name = "" },
            Common with { Name = "Asset" }, Common with { Name = "asset\0" },
            Common with { Name = "\uD800" }, Common with { Name = "\uFFFD" },
            Common with { Cost = 1.0m }, Common with { Cost = 0m }, Common with { Cost = new decimal(0, 0, 0, true, 0) },
            zero, Common with { Scale = -0.0 },
            Common with { Scale = BitConverter.Int64BitsToDouble(0x7ff8000000000001) },
            Common with { Scale = BitConverter.Int64BitsToDouble(0x7ff8000000000002) }
        ];
        var distinct = new List<Asset>();
        void Add(Header h, byte[] bytes)
        {
            var source = bytes.ToArray();
            var first = pool.Read(h, source);
            Array.Fill(source, (byte)99);
            Verify(first, h, bytes);
            Header copy = h with { Name = h.Name is null ? null : new string(h.Name.AsSpan()) };
            var second = pool.Read(copy, bytes);
            var third = pool.Read(h, bytes);
            Verify(second, h, bytes);
            Verify(third, h, bytes);
            Require(first.SameValue(third));
            Require(!ReferenceEquals(first, other.Read(h, bytes)));
            Require(ReferenceEquals(second, third) == (policy != Policy.Copy));
            if (policy is Policy.Strong or Policy.Weak or Policy.Bcl or Policy.Size)
                Require(ReferenceEquals(first, third));
            Require(distinct.All(x => !ReferenceEquals(x, third) && !x.SameValue(third)));
            distinct.Add(third);
        }
        foreach (var h in variants) Add(h, new byte[257]);
        foreach (int i in new[] { 0, 7, 40, 128, 190, 255, 256 })
        {
            var changed = new byte[257];
            changed[i] = 1;
            Add(Common, changed);
        }
        foreach (int length in new[] { 0, 1, 7, 8, 23, 24, 25, 256, 258 }) Add(Common, new byte[length]);
    }

    private static void Boundaries()
    {
        foreach (int limit in new[] { 256, 1024, 4096, 16384, 65536 })
        foreach (int delta in new[] { -1, 0, 1 })
        foreach (var mode in new[] { Policy.Size, Policy.Repeat, Policy.Adaptive, Policy.Bounded })
        {
            var pool = new Store(mode, limit);
            var input = new byte[limit + delta];
            var a = pool.Read(Common, input);
            var b = pool.Read(Common, input);
            var c = pool.Read(Common, input);
            Require(a.SameValue(b) && b.SameValue(c));
            Require(ReferenceEquals(a, b) == (mode == Policy.Size && delta >= 0));
            Require(ReferenceEquals(b, c) == (delta >= 0));
            Require(pool.Count == (delta >= 0 ? 1 : 0));
        }
        try { _ = new Store(Policy.Adaptive, -1); throw new Exception("negative cutoff"); }
        catch (ArgumentOutOfRangeException) { }
    }

    private static void Admission()
    {
        // 64 observations per size band. Keys here occupy separate slots.
        foreach (int repeats in new[] { 7, 8, 9 })
        {
            var gate = new AdmissionWindow();
            for (int i = 0; i < 64; i++)
                Require(gate.Accept(1024, i < repeats + 1 ? 1 : i + 1) == (i > 0 && i <= repeats));
            Require(!gate.Accept(65536, 100));
            Require(gate.Accept(1024, 100) == (repeats >= 8));
            for (int i = 1; i < 64; i++) gate.Accept(1024, i + 100);
            Require(!gate.Accept(1024, 200));
        }
        var hints = new AdmissionWindow();
        Require(!hints.Accept(1024, 1) && !hints.Accept(1024, 1025) && !hints.Accept(1024, 1));
        Require(!hints.Accept(1025, 1)); // same slot and hash, different length
        for (int i = 0; i < 60; i++) Require(!hints.Accept(1024, 20 + i));
        Require(hints.Accept(1025, 1)); // previous window
        var bounded = new Store(Policy.Bounded, 1, IndexKind.Constant);
        bounded.Read(Common, [1]);
        var old = bounded.Read(Common, [1]);
        var different = bounded.Read(Common, [2]); // same stamp, must not share
        var replacement = bounded.Read(Common, [1]);
        Require(bounded.Count == 1 && !ReferenceEquals(old, replacement));
        Require(!old.SameValue(different) && old.SameValue(replacement));
        Verify(old, Common, [1]);
        Verify(different, Common, [2]);

        var repeat = new Store(Policy.Repeat, 1);
        byte[] data = [42];
        var first = repeat.Read(Common, data);
        var second = repeat.Read(Common, data);
        Require(!ReferenceEquals(first, second) && first.SameValue(second));
        Require(ReferenceEquals(second, repeat.Read(Common, data)));
        // A parent comparing children only by identity would miss this match.
        var canonical = new Store(Policy.Strong);
        Require(ReferenceEquals(canonical.Read(first.Metadata, [first[0]]),
                                canonical.Read(second.Metadata, [second[0]])));
    }

    private static void Concurrent(Policy policy, IndexKind index)
    {
        var store = new Store(policy, 256, index);
        var results = new Asset[512];
        Parallel.For(0, results.Length, i =>
        {
            var input = new byte[512];
            input[91] = (byte)(i % 8);
            results[i] = store.Read(Common, input);
        });
        for (int i = 0; i < results.Length; i++)
        {
            var input = new byte[512];
            input[91] = (byte)(i % 8);
            Verify(results[i], Common, input);
            if (policy is Policy.Bcl or Policy.Size or Policy.Strong or Policy.Weak)
                Require(ReferenceEquals(results[i], results[i % 8]));
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference Collected()
    {
        var store = new Store(Policy.Adaptive, 256);
        var bytes = new byte[256];
        store.Read(Common, bytes);
        return new WeakReference(store.Read(Common, bytes));
    }

    private static bool IsAliveAfterCollection(this WeakReference value)
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        return value.IsAlive;
    }
}
