using System.Diagnostics;
using System.Runtime.CompilerServices;
using static Immutive.ValueCollections.Benchmarks.DictionaryDiffModel;
using Pair = System.Collections.Generic.KeyValuePair<int, int>;

namespace Immutive.ValueCollections.Benchmarks;

// Opt-in only. Retain exactly two snapshots and the materialized delta across a forced GC.
internal static class DictionaryDiffProbe
{
    private sealed record Roots(ValueDictionary<int, int>[] Before, ValueDictionary<int, int>[] After, Change[] Changes);
    private static Roots? retained;

    internal static void Run()
    {
        Console.WriteLine("size,scenario,width,skip_shared,round,visits,changes,build_us,update_us,diff_us,total_us,build_B,update_B,diff_B,total_B,live_delta_B");
        foreach (int size in new[] { 4096, 65536 })
        {
            var input = Enumerable.Range(0, size).Select(i => new Pair(i, i)).ToArray();
            Edit[] Locality(int touched) => Enumerable.Range(0, 64)
                .Select(i => i % touched + 64 * (i / touched)).Select(k => new Edit(k, ~k)).ToArray();
            Compare("same", input, [], false);
            Compare("one", input, Locality(1), false);
            Compare("eight", input, Locality(8), false);
            Compare("spread", input, Locality(64), false);
            var mixed = Enumerable.Range(0, 8).SelectMany(k => new Edit[]
                { new(k, -1), new(k + 64, null), new(k + size, 0) }).ToArray();
            Compare("mixed", input, mixed, false);
            Compare("dense", input, input.Select(p => new Edit(p.Key, ~p.Key)).ToArray(), false);
            Compare("rebuilt", input, Locality(1), true);
        }
    }

    private static void Compare(string scenario, Pair[] input, Edit[] edits, bool rebuild)
    {
        // Flat full-scan oracle. A rebuild receives fresh input, with no shared dictionary nodes.
        var original = input.ToDictionary(pair => pair.Key, pair => pair.Value);
        var updated = new Dictionary<int, int>(original);
        foreach (var (key, value) in edits)
        {
            if (value is int v) updated[key] = v;
            else updated.Remove(key);
        }
        var expected = original.Keys.Union(updated.Keys).Order()
            .Select(k => new Change(k, original.TryGetValue(k, out var a) ? a : null,
                updated.TryGetValue(k, out var b) ? b : null))
            .Where(c => c.Before != c.After).ToArray();
        int touched = edits.Select(e => e.Key % 64).Distinct().Count();
        var replacement = rebuild ? updated.ToArray() : null;
        (int Width, bool SkipShared)[] variants = [(1, false), (64, false), (64, true)];
        for (int round = 0; round <= 9; round++)
        {
            // Rotate each variant through each position three times after warm-up.
            for (int index = 0; index < variants.Length; index++)
            {
                var (width, skipShared) = variants[(index + round) % variants.Length];
                long start = GC.GetTotalMemory(true);
                var sample = Measure(input, width, edits, replacement, skipShared);
                long live = GC.GetTotalMemory(true) - start;
                int visits = edits.Length == 0 ? 0 : skipShared && !rebuild
                    ? 2 * touched * (input.Length / width) : 2 * input.Length;
                if (sample.Visits != visits || !retained!.Changes.SequenceEqual(expected))
                    throw new InvalidOperationException($"Wrong diff: {scenario}, width={width}.");
                retained = null;
                if (round == 0) continue;

                double total = sample.Build + sample.Update + sample.Diff;
                long bytes = sample.BuildBytes + sample.UpdateBytes + sample.DiffBytes;
                Console.WriteLine(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                    $"{input.Length},{scenario},{width},{skipShared},{round},{sample.Visits},{expected.Length}," +
                    $"{sample.Build:F2},{sample.Update:F2},{sample.Diff:F2},{total:F2}," +
                    $"{sample.BuildBytes},{sample.UpdateBytes},{sample.DiffBytes},{bytes},{live}"));
            }
        }
        GC.KeepAlive(input);
        GC.KeepAlive(edits);
        GC.KeepAlive(replacement);
        GC.KeepAlive(expected);
    }

    private readonly record struct Sample(int Visits, double Build, double Update,
        double Diff, long BuildBytes, long UpdateBytes, long DiffBytes);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Sample Measure(Pair[] input, int width, Edit[] edits, Pair[]? replacement, bool skipShared)
    {
        long b0 = GC.GetAllocatedBytesForCurrentThread();
        long t0 = Stopwatch.GetTimestamp();
        var before = Build(input, width);
        long t1 = Stopwatch.GetTimestamp();
        long b1 = GC.GetAllocatedBytesForCurrentThread();
        var after = replacement is null ? Update(before, edits) : Build(replacement, width);
        long t2 = Stopwatch.GetTimestamp();
        long b2 = GC.GetAllocatedBytesForCurrentThread();
        var (changes, visits) = Diff(before, after, skipShared);
        long t3 = Stopwatch.GetTimestamp();
        long b3 = GC.GetAllocatedBytesForCurrentThread();

        retained = new(before, after, changes);
        double us = 1_000_000d / Stopwatch.Frequency;
        return new(visits, (t1 - t0) * us, (t2 - t1) * us, (t3 - t2) * us,
            b1 - b0, b2 - b1, b3 - b2);
    }
}
