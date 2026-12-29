// The unit of evidence is one named count. N, the rule and its threshold are fixed.
// A bit in a set refers to a position in 'facts', not to the generated signature.
internal sealed class SearchLimit(string reason) : Exception(reason);

internal sealed class Evidence
{
    internal sealed record Finding(int Min, int Max, bool? Yes, int[] Reasons, int[] Changes)
    {
        public int MinimumSize => Reasons.Length == 0 ? -1 : int.PopCount(Reasons[0]);
    }

    private readonly Box? box;
    private readonly Table? table;
    private readonly int width, n, k;
    public int All => (1 << width) - 1;
    public int Entries => table?.Entries ?? 0;
    public string Route => box == null ? "finite table" : box.HasSubset ? "subset + conjunction" : "conjunction";
    // The analytic path has no per-length table to rebuild.
    private Evidence(Evidence template, int length) =>
        (box, width, n, k) = (template.box, template.width, length, template.k);
    public Evidence? ForLength(int length) => box == null ? null : new Evidence(this, length);

    public Evidence(int[] signatures, int[] facts, int target, int n, int atLeast,
        int budget = 1_000_000, bool allowBox = true)
    {
        if (signatures.Length == 0 || n < 0 || facts.Length is < 1 or > 8 ||
            facts.Any(i => (uint)i >= 16) || (uint)target >= 16)
            throw new ArgumentException("Expected 1..8 facts and a nonempty row domain.");
        (width, this.n, k) = (facts.Length, n, atLeast);
        if (allowBox) box = Box.TryCreate(signatures, facts, target);
        if (box == null) table = new(signatures, facts, target, n, budget);
    }

    public (int Min, int Max) Range(ReadOnlySpan<int> counts, int known) =>
        box != null ? box.Range(n, counts, known) : table!.Range(counts, known);

    public int[] Example(ReadOnlySpan<int> counts, int known, bool maximum) =>
        box != null ? box.Example(n, counts, known, maximum) : table!.Example(counts, known, maximum);

    public bool? Decide(ReadOnlySpan<int> counts, int known)
    {
        var (min, max) = Range(counts, known);
        return min >= k ? true : max < k ? false : null;
    }

    public Finding Explain(ReadOnlySpan<int> counts)
    {
        int all = All;
        var (min, max) = Range(counts, all);
        bool? yes = min >= k ? true : max < k ? false : null;
        if (yes == null) return new(min, max, null, [], []);

        // Sufficient sets are upward closed. If S is not sufficient, then some
        // input agreeing on S has the opposite answer. All \ S may need review.
        Span<bool> proves = stackalloc bool[all + 1];
        for (int s = 0; s <= all; s++) proves[s] = Decide(counts, s) == yes;
        var reasons = new List<int>();
        var changes = new List<int>();
        for (int s = 0; s <= all; s++)
        {
            bool reason = proves[s], change = !proves[all ^ s];
            for (int bits = s; bits != 0 && (reason || change); bits &= bits - 1)
            {
                int smaller = s ^ (bits & -bits);
                reason &= !proves[smaller];
                change &= proves[all ^ smaller];
            }
            if (reason) reasons.Add(s);
            if (change) changes.Add(s);
        }
        return new(min, max, yes, Sorted(reasons), Sorted(changes));

        static int[] Sorted(List<int> masks)
        {
            masks.Sort(static (x, y) => int.PopCount(x) != int.PopCount(y) ?
                int.PopCount(x) - int.PopCount(y) : x - y);
            return masks.ToArray();
        }
    }

    // A finite fallback for arbitrary correlations. The DP visits count vectors,
    // not every sequence. Keep a path attaining each extremum, even for holes.
    private sealed class Table
    {
        private sealed record Path(int Row, Path? Previous);
        private readonly record struct Ends(int Low, int High, Path? Left, Path? Right);
        private readonly Dictionary<ulong, Ends> ranges = [];
        private readonly ulong[] keep;
        private readonly int width, n;
        public int Entries => ranges.Count;

        public Table(int[] signatures, int[] facts, int target, int n, int budget)
        {
            // One byte per counter, with 255 reserved for a missing observation.
            if (n > 64) throw new SearchLimit("General table requires N <= 64.");
            (width, this.n) = (facts.Length, n);
            keep = new ulong[1 << width];
            for (int s = 0; s < keep.Length; s++)
                for (int j = 0; j < width; j++)
                    if ((s & (1 << j)) != 0) keep[s] |= 255UL << (8 * j);
            var rows = new Dictionary<(ulong Delta, int Hit), int>();
            for (int i = 0; i < signatures.Length; i++)
            {
                ulong delta = 0;
                for (int j = 0; j < width; j++)
                    delta |= (ulong)((signatures[i] >> facts[j]) & 1) << (8 * j);
                rows.TryAdd((delta, (signatures[i] >> target) & 1), i);
            }

            void Charge()
            {
                if (budget <= 0) throw new SearchLimit("Incomplete table. No conclusion.");
                budget--;
            }
            var current = new Dictionary<ulong, Ends> { [0] = default };
            for (int step = 0; step < n; step++)
            {
                var next = new Dictionary<ulong, Ends>();
                foreach (var (key, ends) in current)
                    foreach (var ((delta, hit), i) in rows)
                    {
                        Charge();
                        ulong dest = key + delta;
                        int low = ends.Low + hit, high = ends.High + hit;
                        bool exists = next.TryGetValue(dest, out var prev);
                        if (exists && low >= prev.Low && high <= prev.High) continue;
                        next[dest] = new(exists ? Math.Min(low, prev.Low) : low,
                            exists ? Math.Max(high, prev.High) : high,
                            !exists || low < prev.Low ? new(i, ends.Left) : prev.Left,
                            !exists || high > prev.High ? new(i, ends.Right) : prev.Right);
                    }
                current = next;
            }

            // Index the projection of each reachable vector onto every subset.
            foreach (var (key, ends) in current)
                foreach (ulong mask in keep)
                {
                    Charge();
                    ulong dest = key | ~mask;
                    if (!ranges.TryGetValue(dest, out var prev)) ranges.Add(dest, ends);
                    else ranges[dest] = new(Math.Min(ends.Low, prev.Low), Math.Max(ends.High, prev.High),
                        ends.Low < prev.Low ? ends.Left : prev.Left,
                        ends.High > prev.High ? ends.Right : prev.Right);
                }
        }

        private Ends Lookup(ReadOnlySpan<int> counts, int known)
        {
            if (counts.Length != width || (uint)known >= keep.Length) throw new ArgumentException();
            ulong dest = ~keep[known];
            for (int j = 0; j < width; j++)
            {
                if ((known & (1 << j)) == 0) continue;
                if ((uint)counts[j] > n) throw new ArgumentOutOfRangeException(nameof(counts));
                dest |= (ulong)counts[j] << (8 * j);
            }
            return ranges.TryGetValue(dest, out var ends) ? ends : throw new ArgumentException("Impossible counts.");
        }

        public (int Min, int Max) Range(ReadOnlySpan<int> counts, int known)
        {
            var ends = Lookup(counts, known);
            return (ends.Low, ends.High);
        }

        public int[] Example(ReadOnlySpan<int> counts, int known, bool maximum)
        {
            var ends = Lookup(counts, known);
            var path = maximum ? ends.Right : ends.Left;
            int[] input = new int[n];
            for (int i = n - 1; i >= 0; i--)
            {
                input[i] = path!.Row;
                path = path.Previous;
            }
            return input;
        }
    }
}
