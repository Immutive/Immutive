using System.Runtime.CompilerServices;

// For a nonempty bag, Max(f(x)) > k iff at least one f(x) > k.
// Keep the count, and a sufficient interval of limits for which EVERY
// classification in that count is unchanged. Neither list nor maximum needed
// in the summary. The source supplies old rows on subsequent edits.
internal readonly struct Window<T, Q> where T : struct where Q : struct, IRule<T, bool>
{
    private readonly Shared<T> rows;
    private readonly int limit;
    private readonly Counts totals;
    internal int Hits => totals.Hits;
    public int Min => totals.Low;
    public int Max => totals.High;
    public bool Value => rows == null ? throw new InvalidOperationException("Capture first.") : Q.Read(totals.Hits);
    public static int Bytes => Unsafe.SizeOf<Window<T, Q>>();
    private Window(Shared<T> rows, int limit, Counts totals)
        => (this.rows, this.limit, this.totals) = (rows, limit, totals);

    public static Window<T, Q> Start(Shared<T> rows, int limit, int budget)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(budget, Bytes);
        return Build(rows, limit, out _);
    }

    private static Window<T, Q> Build(Shared<T> rows, int limit, out Work work)
    {
        ArgumentNullException.ThrowIfNull(rows, "source");
        if (rows.Count == 0) throw new InvalidOperationException("Sequence contains no elements");
        var c = new Counts { Low = int.MinValue, High = int.MaxValue };
        work = new Work { Rebuilt = true };
        c.Apply(rows.Root, null, limit, ref work);
        return new(rows, limit, c);
    }

    public Window<T, Q> Update(Shared<T> next, out Work work) => Update(next, limit, out work);
    public Window<T, Q> Update(Shared<T> next, int newLimit, out Work work)
    {
        ArgumentNullException.ThrowIfNull(next, "source");
        if (rows == null) throw new InvalidOperationException("Capture first.");
        if (newLimit < Min || newLimit > Max || rows.Count != next.Count)
            return Build(next, newLimit, out work);
        var c = totals;
        work = default;
        c.Apply(next.Root, rows.Root, newLimit, ref work);
        // Removed extrema can leave conservative bounds. Empty sides may
        // safely reopen the entire half-line without finding a successor.
        if (c.Hits == 0) c.High = int.MaxValue;
        if (c.Hits == next.Count) c.Low = int.MinValue;
        return new(next, newLimit, c);
    }

    private struct Counts
    {
        public int Low, High, Hits;
        public void Apply(Shared<T>.Node node, Shared<T>.Node? old, int threshold, ref Work work)
        {
            if (ReferenceEquals(node, old)) return;
            work.Nodes++;
            if (node is Shared<T>.Branch b)
            {
                var prior = old as Shared<T>.Branch;
                Apply(b.Left, prior?.Left, threshold, ref work);
                Apply(b.Right, prior?.Right, threshold, ref work);
                return;
            }
            var page = (Shared<T>.Page)node;
            var before = old as Shared<T>.Page;
            int edit = before?.SingleEdit(page) ?? -1;
            for (int i = edit < 0 ? 0 : edit; i < (edit < 0 ? node.Count : edit + 1); i++)
            {
                if (before != null)
                {
                    work.Compared++;
                    work.Evaluations++;
                    if (Q.Project(before[i]) > threshold) Hits--;
                }
                work.Evaluations++;
                int amount = Q.Project(page[i]);
                if (amount > threshold)
                {
                    Hits++;
                    High = Math.Min(High, amount - 1); // amount cannot be int.MinValue here
                }
                else Low = Math.Max(Low, amount);
            }
        }
    }
}
