namespace Demo.Structural;

// The generator binds these accessors to the actual operands in the two rules.
// Only jobs and teams use Shared<T>. The plan itself can change its bound alone.
internal interface IShape<P, T, J> where T : struct where J : struct
{
    static abstract Shared<T> Teams(P plan);
    static abstract Shared<J> Rows(T team);
    static abstract int Bound(P plan);
    static abstract int Limit(T team);
    static abstract int Weight(J job);
    static abstract int End(J job);
}

internal interface ISink
{
    void Late(int team, int job, int end, int close);
    void Over(int team, long sum, int limit);
}

internal struct Work
{
    public int Teams, Rows, ChangedRows;
}

// A page contains up to 32 positions. A shared input node lets us skip its entire
// subtree. On a direct edit the page token proves which single slot to inspect.
// Cross-version jumps compare the changed pages. Different lengths rebuild.
internal readonly struct ValidationTree<P, T, J, Shape>
    where T : struct where J : struct where Shape : struct, IShape<P, T, J>
{
    private readonly Shared<T> teams;
    private readonly int bound;
    private readonly Cache<Group> root;
    internal Work Stats { get; }
    internal bool Valid => root != null && !root.Value.Fails(bound);

    internal ValidationTree(P plan) : this(plan, default) { }

    private ValidationTree(P plan, ValidationTree<P, T, J, Shape> old)
    {
        teams = Shape.Teams(plan);
        ArgumentNullException.ThrowIfNull(teams, "source");
        bound = Shape.Bound(plan);
        var work = new Work();
        root = Visit<T, Group, Groups>(teams.Root, old.teams?.Root, old.root, ref work);
        Stats = work;
    }

    internal ValidationTree<P, T, J, Shape> Update(P next) => new(next, this);

    // At most Int32.MaxValue terms, each an int widened to long before LINQ Sum.
    // Never sum across groups. An empty page has no violating row even at int.MinValue.
    private readonly record struct Summary(long Sum, int Max, bool Over)
    {
        internal bool Fails(int close) => Over || Max > close;
        internal static Summary Join(Summary a, Summary b) =>
            new(a.Sum + b.Sum, Math.Max(a.Max, b.Max), a.Over || b.Over);
    }

    private readonly record struct Group(Cache<Summary> Rows, int Limit);
    private abstract class Cache<A>(Summary value, int count)
    {
        internal Summary Value => value;
        internal int Count => count;
    }
    private sealed class Pair<A>(Cache<A> left, Cache<A> right) : Cache<A>(Summary.Join(left.Value, right.Value), left.Count + right.Count)
    {
        internal Cache<A> Left => left;
        internal Cache<A> Right => right;
    }
    private sealed class Page<A>(A[] items, Summary value) : Cache<A>(value, items.Length)
    {
        internal A[] Items => items;
    }

    private interface ILevel<X, A>
    {
        static abstract A Project(X input, X prior, A cached, ref Work work);
        static abstract Summary Measure(A item);
    }

    private readonly struct Rows : ILevel<J, Summary>
    {
        public static Summary Project(J input, J prior, Summary cached, ref Work work)
        {
            work.Rows++;
            var result = new Summary(Shape.Weight(input), Shape.End(input), false);
            if (result != cached) work.ChangedRows++;
            return result;
        }
        public static Summary Measure(Summary item) => item;
    }

    private readonly struct Groups : ILevel<T, Group>
    {
        public static Group Project(T input, T prior, Group cached, ref Work work)
        {
            work.Teams++;
            var rows = Shape.Rows(input);
            ArgumentNullException.ThrowIfNull(rows, "source");
            var previous = cached.Rows == null ? null : Shape.Rows(prior).Root;
            return new(Visit<J, Summary, Rows>(rows.Root, previous, cached.Rows, ref work), Shape.Limit(input));
        }
        public static Summary Measure(Group item)
        {
            var rows = item.Rows.Value;
            return new(0, rows.Max, rows.Sum > item.Limit);
        }
    }

    private static Cache<A> Visit<X, A, Level>(Shared<X>.Node node, Shared<X>.Node? prior,
        Cache<A>? cache, ref Work work)
        where X : struct where A : struct, IEquatable<A> where Level : struct, ILevel<X, A>
    {
        if (ReferenceEquals(node, prior)) return cache!;
        if (node.Count != prior?.Count) { prior = null; cache = null; }
        if (node is Shared<X>.Branch branch)
        {
            var old = (Shared<X>.Branch?)prior;
            var pair = (Pair<A>?)cache;
            var left = Visit<X, A, Level>(branch.Left, old?.Left, pair?.Left, ref work);
            var right = Visit<X, A, Level>(branch.Right, old?.Right, pair?.Right, ref work);
            if (ReferenceEquals(left, pair?.Left) && ReferenceEquals(right, pair?.Right)) return pair!;
            return new Pair<A>(left, right);
        }

        var page = (Shared<X>.Page)node;
        var before = (Shared<X>.Page?)prior;
        var saved = (Page<A>?)cache;
        int edit = before == null ? -1 : page.SingleEdit(before);
        A[]? items = saved == null ? new A[page.Count] : null;
        for (int i = Math.Max(0, edit); i < (edit < 0 ? page.Count : edit + 1); ++i)
        {
            A stored = saved == null ? default : saved.Items[i];
            A fresh = Level.Project(page[i], before == null ? default : before[i], stored, ref work);
            if (saved != null && stored.Equals(fresh)) continue;
            items ??= (A[])saved!.Items.Clone();
            items[i] = fresh;
        }
        if (items == null) return saved!;
        Summary total = new(0, int.MinValue, false);
        foreach (var item in items) total = Summary.Join(total, Level.Measure(item));
        // A tie or swap can move the diagnostic while keeping the maximum unchanged.
        return new Page<A>(items, total);
    }

    // Only the grid adapter constructs these positions from its bound UpdateBatch.
    // Limit changes sort before row changes, irrespective of the input order.
    internal readonly struct Edit : IComparable<Edit>
    {
        internal readonly int Team, Job, Amount, End;

        internal Edit(int team, T group) =>
            (Team, Job, Amount, End) = (team, -1, Shape.Limit(group), 0);

        internal Edit(int team, int job, J row)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(job);
            (Team, Job, Amount, End) = (team, job, Shape.Weight(row), Shape.End(row));
        }

        public int CompareTo(Edit other) =>
            Team != other.Team ? Team.CompareTo(other.Team) : Job.CompareTo(other.Job);
    }

    // Input positions are private to this snapshot. Consume them once in order,
    // visiting only those branches with edits or existing violations. No new tree
    // is necessary when the caller only wants diagnostics for a pending draft.
    internal Work Report<S>(ref S sink, Span<Edit> edits = default) where S : struct, ISink
    {
        if (root == null) throw new InvalidOperationException("Capture a plan first.");
        var work = new Work();
        if (edits.Length > 1)
        {
            edits.Sort();
            for (int i = 1; i < edits.Length; i++)
                if (edits[i - 1].CompareTo(edits[i]) == 0)
                    throw new ArgumentException("Duplicate edit position.", nameof(edits));
        }
        ReadOnlySpan<Edit> remaining = edits;
        ReportGroups(root, 0, ref sink, ref work, ref remaining);
        if (!remaining.IsEmpty) throw new ArgumentException("Unexpected edit positions.");
        return work;
    }

    private void ReportGroups<S>(Cache<Group> node, int offset, ref S sink, ref Work work,
        ref ReadOnlySpan<Edit> edits) where S : struct, ISink
    {
        if (!node.Value.Fails(bound) && (edits.IsEmpty || edits[0].Team >= offset + node.Count)) return;
        if (node is Pair<Group> pair)
        {
            ReportGroups(pair.Left, offset, ref sink, ref work, ref edits);
            ReportGroups(pair.Right, offset + pair.Left.Count, ref sink, ref work, ref edits);
            return;
        }
        foreach (var group in ((Page<Group>)node).Items)
        {
            work.Teams++;
            int limit = group.Limit;
            if (!edits.IsEmpty && edits[0].Team == offset && edits[0].Job == -1)
            {
                limit = edits[0].Amount;
                edits = edits[1..];
            }
            long sum = group.Rows.Value.Sum;
            ReportRows(group.Rows, offset, 0, ref sink, ref work, ref edits, ref sum);
            if (sum > limit) sink.Over(offset, sum, limit);
            offset++;
        }
    }

    private void ReportRows<S>(Cache<Summary> node, int team, int offset, ref S sink, ref Work work,
        ref ReadOnlySpan<Edit> edits, ref long sum) where S : struct, ISink
    {
        bool safe = node.Value.Max <= bound;
        if (safe && (edits.IsEmpty || edits[0].Team != team || edits[0].Job >= offset + node.Count)) return;
        if (node is Pair<Summary> pair)
        {
            ReportRows(pair.Left, team, offset, ref sink, ref work, ref edits, ref sum);
            ReportRows(pair.Right, team, offset + pair.Left.Count, ref sink, ref work, ref edits, ref sum);
            return;
        }
        var items = ((Page<Summary>)node).Items;
        for (int i = offset; i < offset + items.Length; i++)
        {
            bool edited = !edits.IsEmpty && edits[0].Team == team && edits[0].Job < offset + items.Length;
            if (safe)
            {
                if (!edited) break;
                i = edits[0].Job;
            }
            work.Rows++;
            var item = items[i - offset];
            int end = item.Max;
            if (edited && edits[0].Job == i)
            {
                sum += edits[0].Amount - item.Sum;
                end = edits[0].End;
                edits = edits[1..];
            }
            if (end > bound) sink.Late(team, i, end, bound);
        }
    }
}
