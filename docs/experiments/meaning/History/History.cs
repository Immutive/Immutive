readonly record struct Step(int Amount, int Min, int Max, bool Spill = false);
readonly record struct Interval(int Min, int Max);
readonly record struct Violation(int Index, long Level);

// A segment is a partial function. On [Low, High] it maps x to min(x + Delta, Cap).
// The domain includes all intermediate checks. A reversed interval means impossible.
// At most Int32.MaxValue Int32 amounts, so even unconstrained sums fit in Int64.
readonly record struct Segment(long Delta, long Cap, long Low, long High)
{
    public static Segment Identity => new(0, int.MaxValue, int.MinValue, int.MaxValue);
    private static Segment Empty => new(0, 0, 1, 0);
    public bool Admits(int x) => Low <= x && x <= High;
    public long Apply(long x) => Math.Min(x + Delta, Cap);

    public static Segment Of(Step e) => e.Min > e.Max ? Empty : new(
        e.Amount, e.Max, Math.Max(int.MinValue, (long)e.Min - e.Amount),
        e.Spill ? int.MaxValue : Math.Min(int.MaxValue, (long)e.Max - e.Amount));

    public Segment Then(Segment next)
    {
        if (Low > High || next.Low > next.High || Cap < next.Low) return Empty;
        return new(Delta + next.Delta, next.Apply(Cap),
            Math.Max(Low, next.Low - Delta),
            Cap <= next.High ? High : Math.Min(High, next.High - Delta));
    }
}

sealed class History
{
    private abstract class Node(int count, Segment map)
    {
        public readonly int Count = count;
        public readonly Segment Map = map;
    }
    private abstract class Block(int count, Segment map) : Node(count, map)
    {
        public abstract ReadOnlySpan<Step> Steps { get; }
    }
    private sealed class Single(Step step) : Block(1, Segment.Of(step))
    {
        private readonly Step value = step;
        public override ReadOnlySpan<Step> Steps => new(in value);
    }
    private sealed class Page(Step[] owned) : Block(owned.Length, Summarize(owned))
    {
        public override ReadOnlySpan<Step> Steps => owned;

        private static Segment Summarize(Step[] items)
        {
            var map = Segment.Identity;
            foreach (var item in items) map = map.Then(Segment.Of(item));
            return map;
        }
    }
    private sealed class Pair(Node left, Node right)
        : Node(left.Count + right.Count, left.Map.Then(right.Map))
    {
        public readonly Node Left = left, Right = right;
    }

    private readonly Node root;
    private readonly int opening;
    private History(int opening, Node root) => (this.opening, this.root) = (opening, root);
    public int Final => (int)root.Map.Apply(opening);

    public static History Create(int opening, ReadOnlySpan<Step> steps, int blockSize = 16)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(blockSize, 1);
        if (steps.IsEmpty) throw new ArgumentException("Expected at least one step");
        Node root = Build(steps);
        if (!root.Map.Admits(opening)) throw new ArgumentException("Invalid history");
        return new(opening, root);

        Node Build(ReadOnlySpan<Step> span)
        {
            if (span.Length == 1) return new Single(span[0]);
            if (span.Length <= blockSize) return new Page(span.ToArray());
            int mid = span.Length / 2;
            return new Pair(Build(span[..mid]), Build(span[mid..]));
        }
    }

    public Interval AllowedAt(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, root.Count);
        int level = opening;
        var suffix = Segment.Identity;
        Node node = root;
        while (node is Pair pair)
        {
            if (index < pair.Left.Count)
            {
                suffix = pair.Right.Map.Then(suffix);
                node = pair.Left;
            }
            else
            {
                index -= pair.Left.Count;
                level = (int)pair.Left.Map.Apply(level);
                node = pair.Right;
            }
        }
        var steps = ((Block)node).Steps;
        for (int i = 0; i < index; i++) level = (int)Segment.Of(steps[i]).Apply(level);
        for (int i = steps.Length - 1; i > index; i--) suffix = Segment.Of(steps[i]).Then(suffix);

        // x + amount == amount + x. Interpret the unknown amount as the input.
        var map = Segment.Of(steps[index] with { Amount = level }).Then(suffix);
        return new((int)map.Low, (int)map.High); // The original amount is a witness.
    }

    public History? Change(int index, int amount, out Violation? failure)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, root.Count);
        int level = opening;
        bool unchanged = false;
        failure = Check(root, 0);
        if (failure != null) return null;
        return unchanged ? this : new(opening, Replace(root, index, amount));

        // Skip valid unchanged subtrees. Descend only to the edit and the first failure.
        Violation? Check(Node node, int start)
        {
            bool edited = start <= index && index < start + node.Count;
            if (!edited && node.Map.Admits(level))
            {
                level = (int)node.Map.Apply(level);
                return null;
            }
            if (node is Pair pair)
                return Check(pair.Left, start) ?? Check(pair.Right, start + pair.Left.Count);

            foreach (var step in ((Block)node).Steps)
            {
                if (start == index) unchanged = amount == step.Amount;
                var map = Segment.Of(start == index ? step with { Amount = amount } : step);
                if (!map.Admits(level)) return new(start, (long)level + map.Delta);
                level = (int)map.Apply(level);
                start++;
            }
            return null;
        }
    }

    private static Node Replace(Node node, int index, int amount)
    {
        if (node is Block block)
        {
            if (block.Count == 1) return new Single(block.Steps[0] with { Amount = amount });
            var copy = block.Steps.ToArray();
            copy[index] = copy[index] with { Amount = amount };
            return new Page(copy);
        }
        var pair = (Pair)node;
        return index < pair.Left.Count
            ? new Pair(Replace(pair.Left, index, amount), pair.Right)
            : new Pair(pair.Left, Replace(pair.Right, index - pair.Left.Count, amount));
    }
}
