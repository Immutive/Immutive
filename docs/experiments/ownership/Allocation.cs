using System.Collections.Immutable;
using Immutive.ValueCollections;

// Measure the freeze step only, with exclusive source storage and identical
// content and ref-slot reset. No writable alias survives a transfer.
static class Allocation
{
    delegate IReadOnlyList<T> Freeze<T>(ref T[] source);

    public static void Run<T>(T item, TextWriter output) where T : struct
    {
        foreach (int n in new[] { 0, 8, 1_024, 65_536, 1_000_000 })
        {
            long Measure(Freeze<T> action)
            {
                int runs = Math.Clamp(1_000_000 / Math.Max(n, 1), 3, 256);
                long bytes = 0;
                for (int i = -1; i < runs; i++)
                {
                    var input = new T[n];
                    input.AsSpan().Fill(item);
                    long before = GC.GetAllocatedBytesForCurrentThread();
                    var snapshot = action(ref input);
                    if (i >= 0) bytes += GC.GetAllocatedBytesForCurrentThread() - before;
                    if (input.Length != 0 || snapshot.Count != n || snapshot.Any(x => !EqualityComparer<T>.Default.Equals(x, item)))
                        throw new Exception("Snapshot or reset mismatch");
                }
                return bytes / runs;
            }
            var standard = Measure((ref T[] items) =>
            {
                var copy = ImmutableArray.CreateRange(items);
                items = [];
                return copy;
            });
            var safe = Measure((ref T[] items) =>
            {
                var copy = new ValueArray<T>(items);
                items = [];
                return copy;
            });
            var transfer = Measure((ref T[] items) => ValueArray<T>.UnsafeMoveFrom(ref items));
            output.WriteLine($"{typeof(T).Name},{n},{standard},{safe},{transfer}");
        }
    }
}
