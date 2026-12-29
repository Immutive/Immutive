// Piecewise constant tests on one independent field. Walk both partitions
// together. The last cell ends at Int32.MaxValue (never compute MaxValue+1).
internal sealed class Axis(string name, int[] starts, int[] bits)
{
    private readonly string field = name;
    private readonly int[] codes = bits, boundaries = starts;
    private readonly int mask = bits.Aggregate(0, (m, x) => m | x);

    public bool Compatible(int left, Axis other, int right)
    {
        if (field != other.field) return true;
        left &= mask;
        right &= other.mask;
        int i = 0, j = 0;
        while (true)
        {
            if (codes[i] == left && other.codes[j] == right) return true;
            long a = i + 1 == codes.Length ? long.MaxValue : boundaries[i + 1];
            long b = j + 1 == other.codes.Length ? long.MaxValue : other.boundaries[j + 1];
            if (a == long.MaxValue && b == long.MaxValue) return false;
            if (a <= b) i++;
            if (b <= a) j++;
        }
    }
}

// A different question about the same snapshot. This transfers evidence,
// never a person's approval of the old rule.
internal sealed partial class View<T>
{
    public View<T> Ask(Query<T> next, bool useIntervals = true)
    {
        int n = Rows.Count;
        var map = next.Atoms.Select(a => query.Atoms.ToList().IndexOf(a)).ToArray();
        // Join on identical tests. Intersecting cuts also rules out pairs like
        // Yen < 10000 and Yen >= 50000. Independent fields make the join exact.
        Span<int> choices = stackalloc int[2] { 0, 0 };
        foreach (int old in query.Signatures)
        foreach (int fresh in next.Signatures)
        {
            bool compatible = true;
            for (int i = 0; i < map.Length; i++)
                if (map[i] >= 0 && (((old >> map[i]) ^ (fresh >> i)) & 1) != 0) { compatible = false; break; }
            if (compatible && useIntervals)
                foreach (var a in query.Axes)
                foreach (var b in next.Axes)
                    if (!a.Compatible(old, b, fresh)) compatible = false;
            if (compatible) choices[query.Hit(old)] |= 1 << next.Hit(fresh);
        }
        // Each old hit or miss can contribute 0, 1 or either to the new count.
        // Both extrema are linear in the old count, hence attained at endpoints.
        static int Low(int options) => options == 2 ? 1 : 0;
        static int High(int options) => options == 1 ? 0 : 1;
        int Scale(int h, int yes, int no) => h * yes + (n - h) * no;
        var range = new Bounds(
            Scale(choices[1] == 2 ? Possible.Min : Possible.Max, Low(choices[1]), Low(choices[0])),
            Scale(choices[1] == 1 ? Possible.Min : Possible.Max, High(choices[1]), High(choices[0])));
        var mode = next.Threshold == null ? Memory.Exact : Memory.Answer;
        if (range.Answers(next.Threshold))
            return new(next, Rows, mode, null, null, range, 0, 0, "規則の含意");
        if (counts != null && next.Plan(n) is { } proof)
        {
            var mapped = new int[map.Length];
            int known = 0;
            for (int i = 0; i < map.Length; i++)
                if (map[i] >= 0) { mapped[i] = counts[map[i]]; known |= 1 << i; }
            var (min, max) = proof.Range(mapped, known);
            range = range.Meet(min, max);
            if (range.Answers(next.Threshold))
                return new(next, Rows, mode, null, null, range, 0, 0, "既存の件数を組み合わせて確定");
        }
        int reads = 0;
        range = Refine(next, Rows, range, -1, 0, null, null, ref reads);
        return new(next, Rows, mode, null, null, range, 0, reads, "追加の行が必要");
    }
}
