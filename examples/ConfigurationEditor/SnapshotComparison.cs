using System.Collections.Immutable;
using System.Diagnostics;
using Immutive.ValueCollections;

// Used only by the two examples' --compare snapshots commands.
internal static class SnapshotComparison
{
    internal static void Run<TDraft, T>(TDraft input, ValueArray<T> previous, int edits,
        Func<TDraft> rebuild, Func<TDraft, ImmutableArray<T>> rows, Func<T, int> key,
        Func<T, T> change, Func<TDraft, ValueArray<T>> accept) where T : class where TDraft : class
    {
        var original = rows(input);
        int n = original.Length;
        var before = original.ToArray();
        var expected = original.Select((row, i) => i < edits ? change(row) : row).ToArray();
        var candidate = rebuild();

        // Both alternatives know the affected positions and have no insertions or moves.
        // Preserve the generated editor's checks for changed or duplicated keys.
        ValueArray<T> Replace(bool builder)
        {
            if (edits == 0) return previous;
            var buffer = builder ? new ValueListBuilder<T>(previous, ValueListStorage.Array) : null;
            var array = builder ? Array.Empty<T>() : new T[n];
            var seen = new HashSet<int>(n);
            for (int i = 0; i < n; i++)
            {
                var item = i < edits ? change(original[i]) : original[i];
                if (key(item) != key(original[i]) || !seen.Add(key(item)))
                    throw new InvalidOperationException("Row key");
                if (buffer is null) array[i] = item;
                else if (i < edits) buffer[i] = item;
            }
            // This local array has never escaped. No writable alias survives the transfer.
            return buffer is null ? ValueArray<T>.UnsafeMoveFrom(ref array) : (ValueArray<T>)buffer.MoveToImmutable();
        }

        int Check(ReadOnlySpan<T> actual)
        {
            if (!actual.SequenceEqual(expected) || !original.AsSpan().SequenceEqual(before) ||
                !previous.AsSpan().SequenceEqual(before)) throw new InvalidOperationException("Snapshot changed");
            int shared = 0;
            for (int i = 0; i < n; i++)
            {
                bool same = ReferenceEquals(actual[i], before[i]);
                if (same) shared++;
                if (same != (i >= edits) || !ReferenceEquals(previous[i], before[i]))
                    throw new InvalidOperationException("Row sharing");
            }
            return shared;
        }

        (string Name, Func<object> Run)[] modes =
        [
            ("rebuild", () => rebuild()),
            ("wrap", () => new ValueArray<T>(rows(candidate))),
            ("accept", () => accept(candidate)),
            ("current", () => new ValueArray<T>(rows(rebuild()))),
            ("array", () => Replace(false)),
            ("builder", () => Replace(true))
        ];
        int Verify(object result) => result is TDraft draft
            ? Check(rows(draft).AsSpan()) : Check(((ValueArray<T>)result).AsSpan());
        foreach (var mode in modes) Verify(mode.Run());
        const int iterations = 512;
        for (int round = -1; round < 12; round++)
        for (int i = 0; i < modes.Length; i++)
        {
            var (name, run) = modes[(i + round + modes.Length) % modes.Length];
            object result = null!;
            long startBytes = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            for (int j = 0; j < iterations; j++) result = run();
            double ns = Stopwatch.GetElapsedTime(start).TotalNanoseconds / iterations;
            double bytes = (GC.GetAllocatedBytesForCurrentThread() - startBytes) / (double)iterations;
            int shared = Verify(result);
            if (round >= 0) Console.WriteLine(FormattableString.Invariant(
                $"{n},{edits},{name},{round},{ns:F2},{bytes:F2},{shared}"));
        }
    }
}
