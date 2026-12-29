// A signed conjunction over independent Boolean facts, optionally with a
// narrower predicate that singles out one positive combination.
internal sealed class Box
{
    private readonly int width, required, positive;
    private readonly int[] representatives;
    private readonly int subsetBit, fixedCode;
    public bool HasSubset => subsetBit != 0;

    private Box(int width, int required, int positive, int[] representatives, int subsetBit, int fixedCode) =>
        (this.width, this.required, this.positive, this.representatives, this.subsetBit, this.fixedCode) =
        (width, required, positive, representatives, subsetBit, fixedCode);

    public static Box? TryCreate(int[] signatures, int[] facts, int target)
    {
        if (facts.Length is < 1 or > 8 || (uint)target >= 32 || facts.Any(i => (uint)i >= 32)) return null;
        int size = 1 << facts.Length;
        var rows = new int[size];
        Array.Fill(rows, -1);
        int ones = size - 1, zeros = size - 1;
        for (int i = 0; i < signatures.Length; i++)
        {
            int code = 0;
            for (int j = 0; j < facts.Length; j++)
                code |= ((signatures[i] >> facts[j]) & 1) << j;
            if (rows[code] >= 0 && ((signatures[i] ^ signatures[rows[code]]) & (1 << target)) != 0)
                return null; // same facts but different target
            rows[code] = i;
            if ((signatures[i] & (1 << target)) == 0) continue;
            ones &= code;
            zeros &= ~code;
        }
        int subsetBit = 0, fixedCode = 0;
        int present = rows.Count(i => i >= 0);
        if (present != size)
        {
            // Exactly one P=true pattern and 2^(width-1) other patterns
            // imply the complete P=false cube. Both copies must be positive.
            if (present != size / 2 + 1) return null;
            for (int bit = 1; bit < size; bit <<= 1)
            {
                int single = -1;
                for (int code = 0; code < size; code++)
                {
                    if ((code & bit) == 0 || rows[code] < 0) continue;
                    if (single >= 0) { single = -1; break; }
                    single = code;
                }
                if (single < 0 || (signatures[rows[single]] & signatures[rows[single ^ bit]] & (1 << target)) == 0)
                    continue;
                (subsetBit, fixedCode) = (bit, single);
                break;
            }
            if (subsetBit == 0) return null;
        }
        // The literals shared by all positive rows must also exclude every negative.
        for (int code = 0; code < size; code++)
        {
            if (rows[code] < 0) continue;
            bool match = (code & (ones | zeros)) == ones;
            if (match != ((signatures[rows[code]] & (1 << target)) != 0)) return null;
        }
        return new(facts.Length, ones | zeros, ones, rows, subsetBit, fixedCode);
    }

    // When P is unknown, replacing every P=true row by its P=false copy
    // preserves all other counts and the answer, so zero is sufficient.
    private int Pinned(ReadOnlySpan<int> counts, int known) =>
        (known & subsetBit) == 0 ? 0 : counts[int.TrailingZeroCount(subsetBit)];

    public (int Min, int Max) Range(int n, ReadOnlySpan<int> counts, int known)
    {
        if (n < 0 || counts.Length != width || (uint)known >= representatives.Length)
            throw new ArgumentException("Invalid size or fact selection.");
        int pinned = Pinned(counts, known);
        if ((uint)pinned > n) throw new ArgumentOutOfRangeException(nameof(counts));
        int free = n - pinned;
        // Extremal unions of failing rows: cover as much as possible, or nest them.
        int min = (required & ~known) == 0 ? free : 0, max = free;
        for (int j = 0; j < width; j++)
        {
            int bit = 1 << j;
            if ((known & bit) == 0) continue;
            if ((uint)counts[j] > n) throw new ArgumentOutOfRangeException(nameof(counts));
            int count = counts[j] - ((fixedCode & bit) == 0 ? 0 : pinned);
            if ((uint)count > free) throw new ArgumentException("Counts conflict with the subset.");
            if ((required & bit) == 0) continue;
            int misses = (positive & bit) == 0 ? count : free - count;
            min = Math.Max(0, min - misses);
            max = Math.Min(max, free - misses);
        }
        return (min + pinned, max + pinned);
    }

    public int[] Example(int n, ReadOnlySpan<int> counts, int known, bool maximum)
    {
        if (n > 4096) throw new NotSupportedException("Witness too large for expansion.");
        _ = Range(n, counts, known);
        var codes = new int[n];
        if (n == 0) return codes;
        int pinned = Pinned(counts, known), free = n - pinned;
        Array.Fill(codes, positive, 0, free);
        Array.Fill(codes, fixedCode, free, pinned);
        int offset = 0;
        for (int j = 0; j < width && free > 0; j++)
        {
            int bit = 1 << j;
            if (bit == subsetBit) continue;
            int flips = maximum ? 0 : free;
            if ((known & bit) != 0)
            {
                int count = counts[j] - ((fixedCode & bit) == 0 ? 0 : pinned);
                flips = (positive & bit) == 0 ? count : free - count;
            }
            for (int i = 0; i < flips; i++) codes[(offset + i) % free] ^= bit;
            // At the minimum, failures cover consecutive rows, wrapping only after
            // all rows have failed. Irrelevant columns do not consume that space.
            if (!maximum && (required & bit) != 0) offset = (offset + flips) % free;
        }
        for (int i = 0; i < n; i++) codes[i] = representatives[codes[i]];
        return codes;
    }

    public static void Check()
    {
        // Three required literals (one negated), one irrelevant, in shuffled order.
        int[] facts = [3, 1, 0, 2];
        int[] rows = Enumerable.Range(0, 16).Reverse().Select(i => (i & 13) == 9 ? i | 16 : i).ToArray();
        var box = TryCreate(rows, facts, 4)!;
        Checks.Require(!box.HasSubset);
        Checks.Require(TryCreate(rows[1..], facts, 4) == null); // missing combination
        Checks.Require(TryCreate([.. rows, 16], facts, 4) == null); // ambiguous
        Checks.Require(TryCreate([0, 5, 6, 3], [0, 1], 2) == null); // XOR
        const int m = int.MaxValue;
        Checks.Require(box.Range(m, [m, 1, m, 0], 15) == (m, m));
        Checks.Require(box.Range(m, [0, m, 0, m], 15) == (0, 0));
        int[] special = Enumerable.Range(0, 8).Append(13).Select(i => (i & 7) == 5 ? i | 16 : i).ToArray();
        var subset = TryCreate(special, facts, 4)!;
        Checks.Require(subset.HasSubset && subset.Range(m, [m, 0, m, m], 15) == (m, m));
        Checks.Require(TryCreate([.. special[..^1], 14 | 16], facts, 4) == null); // negative counterpart
        Checks.Require(TryCreate([.. special[..^1], 13], facts, 4) == null); // negative subset
        Checks.Require(subset.Range(4, [1, 2, 2, 2], 15) == (1, 2));
        Checks.Require(subset.Range(4, [1, 2, 2, 2], 14) == (0, 2));
        foreach (int[] bad in new int[][] { [2, 2, 2, 2], [2, 0, 1, 2] })
        {
            try { subset.Range(3, bad, 15); throw new InvalidOperationException("Inconsistent counts accepted."); }
            catch (ArgumentException) { }
        }
        int cases = 0;
        for (int n = 0; n <= 3; n++)
            for (int known = 0; known < 16; known++)
            {
                int[] Counts(int[] input) => facts.Select((f, j) => (known & (1 << j)) == 0 ? 0 :
                    input.Count(i => (rows[i] & (1 << f)) != 0)).ToArray();
                int Hits(int[] input) => input.Count(i => (rows[i] & 16) != 0);
                var inputs = Enumerable.Range(0, 1 << (4 * n)).Select(code =>
                    Enumerable.Range(0, n).Select(i => (code >> (4 * i)) & 15).ToArray());
                foreach (var group in inputs.GroupBy(input => Counts(input).Aggregate(0, (x, y) => 4 * x + y)))
                {
                    var counts = Counts(group.First());
                    var (min, max) = box.Range(n, counts, known);
                    Checks.Require(min == group.Min(Hits) && max == group.Max(Hits));
                    foreach (bool high in new[] { false, true })
                    {
                        var example = box.Example(n, counts, known, high);
                        Checks.Require(Counts(example).SequenceEqual(counts) && Hits(example) == (high ? max : min));
                    }
                    cases++;
                }
            }
        Console.WriteLine($"Signed conjunction: {cases} bounds and their two witnesses.");
    }
}
