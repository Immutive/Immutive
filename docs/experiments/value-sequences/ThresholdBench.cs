using System.Collections.Immutable;

// Both baselines expose a single consumer operation. Private construction keeps
// ownership, sign and uniqueness checks at the boundary in every implementation.
internal static class ThresholdBench
{
    internal sealed class Baseline
    {
        private readonly ImmutableArray<int> stored;
        private readonly int start, step, count;

        private Baseline(ImmutableArray<int> values) => stored = values;
        private Baseline(int start, int step, int count) => (this.start, this.step, this.count) = (start, step, count);

        public static Baseline Standard(int[] input)
        {
            var values = ImmutableArray.CreateRange(input);
            if (!values.IsEmpty && values[0] < 0) throw new ArgumentException();
            for (int i = 1; i < values.Length; i++)
                if (values[i - 1] >= values[i]) throw new ArgumentException();
            return new(values);
        }

        // Same shortcut as the consumer; no sorted collection needed here.
        public static Baseline Hand(int[] input) =>
            RegularInput.TryRead(input, out int start, out int step)
                ? new(start, step, input.Length)
                : Standard(input);

        public int LowerBound(int key)
        {
            if (step != 0)
                return key <= start ? 0 : (int)Math.Min(count, ((long)key - start + step - 1) / step);
            // Unique by construction, so any match is the first one.
            int index = stored.BinarySearch(key);
            return index < 0 ? ~index : index;
        }
    }

    public static readonly Func<int[], Baseline>[] Baselines = [Baseline.Standard, Baseline.Hand];

    public static void Run(int rounds, string path)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(rounds, 2);
        using var csv = File.CreateText(path);
        csv.WriteLine("n,source,operation,implementation,round,iterations,ns,allocated_B,live_B");
        foreach (int n in new[] { 64, 4096 })
        foreach (string source in new[] { "regular", "irregular", "end", "late" })
        {
            var measure = new Measure(csv, n, source, rounds);
            int[] input = Enumerable.Range(0, n).Select(i => 5 + 4 * i + (source == "irregular" ? i / 7 : 0)).ToArray();
            if (source == "end") input[^1]++;
            if (source == "late") input[^2]++;
            var random = new Random(83);
            int[] keys = Enumerable.Range(0, 1024).Select(i => input[random.Next(n)] + i % 2).ToArray();
            int[] expected = keys.Select(k => input.Count(x => x < k)).ToArray();

            void Register<T>(string name, Func<T> build, Func<T, int, int> lower) where T : class
            {
                T data = build();
                for (int i = 0; i < keys.Length; i++)
                    if (lower(data, keys[i]) != expected[i]) throw new InvalidOperationException(name);
                measure.Live("live", name, () => build(), 4 * n);
                measure.Add("build", name, _ => { GC.KeepAlive(build()); return 1; });
                measure.Add("lookup", name, i => lower(data, keys[i & 1023]));
                foreach (int searches in new[] { 64, 1024 })
                {
                    measure.Add($"total{searches}", name, i =>
                    {
                        T current = build();
                        int result = 0;
                        for (int j = 0; j < searches; j++)
                            result += lower(current, keys[(193 * i + j) & 1023]);
                        return result;
                    });
                }
            }
            Register("ImmutableArray", () => Baseline.Standard(input), (a, k) => a.LowerBound(k));
            Register("Hand", () => Baseline.Hand(input), (a, k) => a.LowerBound(k));
            Register("Direct", () => Thresholds.FromInput(input), (a, k) => a.Values.LowerBound(k));
            Register("Composed", () => Thresholds.From(ValueSortedSequence<int>.FromSorted(input)),
                (a, k) => a.Values.LowerBound(k));
            measure.Run();
        }
    }
}
