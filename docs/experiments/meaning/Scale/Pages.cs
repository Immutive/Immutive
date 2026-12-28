using Node = Shared<Line>.Node;
using Branch = Shared<Line>.Branch;
using Page = Shared<Line>.Page;

// Keep one aggregate per subtree up to the requested width. Only the path
// above a changed subtree is copied. The input leaves still have 32 slots.
internal sealed class Pages
{
    private class Summary(MoneySum sum) { internal MoneySum Sum => sum; }
    private sealed class Pair(Summary left, Summary right, MoneySum sum) : Summary(sum)
    {
        internal Summary Left => left;
        internal Summary Right => right;
    }

    private readonly Node input;
    private readonly Summary root;
    private readonly int width;
    public decimal Total { get; }
    public FoldStats Stats { get; }
    public bool SequentialFallback { get; }

    public static Pages Capture(Order order, int width)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        return new Pages(order, width, null);
    }

    public Pages Update(Order next) => new(next, width, this);

    private Pages(Order order, int width, Pages? prior)
    {
        ArgumentNullException.ThrowIfNull(order.Lines, "source");
        input = order.Lines.Root;
        this.width = width;
        // The input tree has a deterministic shape for a given length.
        if (prior?.input.Count != input.Count) prior = null;
        var work = new Work();
        try
        {
            root = Visit(input, prior?.input, prior?.root, ref work);
        }
        catch (ArithmeticException)
        {
            // A prior sum can overflow before the first failing projection.
            _ = Pricing.Total(order);
            throw;
        }
        Stats = new(work.Nodes, work.Skipped, work.Compared, work.Projected, work.Combined);
        if (prior != null && ReferenceEquals(root, prior.root))
            Total = prior.Total; // Even a previous sequential result is reusable for a memo edit.
        else
        {
            SequentialFallback = !root.Sum.Safe;
            Total = SequentialFallback ? Pricing.Total(order) : root.Sum.Value;
        }
    }

    private struct Work { public int Nodes, Skipped, Compared, Projected, Combined; }

    private Summary Visit(Node node, Node? previous, Summary? saved, ref Work work)
    {
        work.Nodes++;
        if (ReferenceEquals(node, previous))
        {
            work.Skipped += node.Count;
            return saved!;
        }
        if (node is Branch branch && node.Count > width)
        {
            var before = (Branch?)previous;
            var pair = (Pair?)saved;
            var left = Visit(branch.Left, before?.Left, pair?.Left, ref work);
            var right = Visit(branch.Right, before?.Right, pair?.Right, ref work);
            if (ReferenceEquals(left, pair?.Left) && ReferenceEquals(right, pair?.Right)) return pair!;
            work.Combined++;
            return new Pair(left, right, MoneySum.Combine(left.Sum, right.Sum));
        }

        // At the cache boundary first ask whether any relevant field changed.
        // Only a witness triggers a scan of this whole subtree.
        int compared = work.Compared;
        if (previous != null && Equivalent(node, previous, ref work))
        {
            work.Skipped += node.Count - (work.Compared - compared);
            return saved!;
        }
        work.Projected += node.Count;
        work.Combined += Math.Max(0, node.Count - 1);
        return new Summary(Scan(node, ref work));
    }

    private static bool Equivalent(Node a, Node b, ref Work work)
    {
        if (ReferenceEquals(a, b)) return true;
        if (a is Branch left && b is Branch right)
        {
            work.Nodes++;
            if (!Equivalent(left.Left, right.Left, ref work)) return false;
            work.Nodes++;
            return Equivalent(left.Right, right.Right, ref work);
        }
        var x = (Page)a;
        var y = (Page)b;
        int edit = x.SingleEdit(y);
        int end = edit < 0 ? x.Count : edit + 1;
        for (int i = Math.Max(0, edit); i < end; i++)
        {
            work.Compared++;
            if (!Pricing.Equivalent(x[i], y[i])) return false;
        }
        return true;
    }

    private static MoneySum Scan(Node node, ref Work work)
    {
        if (node is Branch branch)
        {
            work.Nodes += 2;
            return MoneySum.Combine(Scan(branch.Left, ref work), Scan(branch.Right, ref work));
        }
        var page = (Page)node;
        if (page.Count == 0) return default;
        var sum = Pricing.Project(page[0]);
        for (int i = 1; i < page.Count; i++)
            sum = MoneySum.Combine(sum, Pricing.Project(page[i]));
        return sum;
    }
}
