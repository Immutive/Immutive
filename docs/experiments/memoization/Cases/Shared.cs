using System.Collections;

// Fixed-size pages and path copying. T is an immutable value in the generated plans.
internal sealed class Shared<T> : IEnumerable<T> where T : struct
{
    private const int Width = 32;
    internal abstract class Node(int count)
    {
        internal int Count => count;
        internal abstract Node Replace(int index, T value);
    }

    internal sealed class Branch(Node left, Node right) : Node(left.Count + right.Count)
    {
        internal Node Left => left;
        internal Node Right => right;
        internal override Node Replace(int index, T value) => index < left.Count
            ? new Branch(left.Replace(index, value), right)
            : new Branch(left, right.Replace(index - left.Count, value));
    }

    internal sealed class Page : Node
    {
        private readonly T[] items;
        private readonly object version = new();
        private readonly object? parent;
        private readonly int edited;

        private Page(T[] owned, object? parent = null, int edited = -1) : base(owned.Length)
            => (items, this.parent, this.edited) = (owned, parent, edited);

        internal static Page Create(int start, int count, Func<int, T> init)
        {
            var items = new T[count];
            for (int i = 0; i < count; i++) items[i] = init(start + i);
            return new Page(items);
        }

        internal T this[int index] => items[index];

        internal override Node Replace(int index, T value)
        {
            var copy = (T[])items.Clone();
            copy[index] = value;
            return new Page(copy, version, index);
        }

        // The token does not point back to its owner. It proves a single edit in
        // either direction without keeping the page or a chain of ancestors alive.
        internal int SingleEdit(Page other) => ReferenceEquals(parent, other.version) ? edited
            : ReferenceEquals(version, other.parent) ? other.edited : -1;
    }

    internal Node Root { get; }
    private Shared(Node root) => Root = root;
    public int Count => Root.Count;

    public static Shared<T> Create(int count, Func<int, T> init)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        ArgumentNullException.ThrowIfNull(init);
        return new Shared<T>(Build(0, count));

        Node Build(int start, int length)
        {
            if (length <= Width) return Page.Create(start, length, init);
            int left = (((length - 1) / Width + 1) / 2) * Width;
            return new Branch(Build(start, left), Build(start + left, length - left));
        }
    }

    public T this[int index]
    {
        get
        {
            ArgumentOutOfRangeException.ThrowIfNegative(index);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, Count);
            Node node = Root;
            while (node is Branch pair)
            {
                if (index < pair.Left.Count) node = pair.Left;
                else { index -= pair.Left.Count; node = pair.Right; }
            }
            return ((Page)node)[index];
        }
    }

    public Shared<T> SetItem(int index, T value)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, Count);
        return new Shared<T>(Root.Replace(index, value));
    }

    public IEnumerator<T> GetEnumerator()
    {
        var stack = new Stack<Node>(32);
        stack.Push(Root);
        while (stack.TryPop(out var node))
        {
            while (node is Branch pair)
            {
                stack.Push(pair.Right);
                node = pair.Left;
            }
            var page = (Page)node;
            for (int i = 0; i < page.Count; i++) yield return page[i];
        }
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

internal readonly record struct FoldStats(int Nodes, int Skipped, int Compared, int Projected, int Combined);

// The aggregate tree mirrors the input. combine must be associative in input
// order with default(A) as identity. equivalent(x,y) implies project(x) == project(y).
internal sealed class Fold<T, A> where T : struct where A : struct
{
    private abstract class Summary(A value) { internal A Value => value; }
    private sealed class Pair(Summary left, Summary right, A value) : Summary(value)
    {
        internal Summary Left => left;
        internal Summary Right => right;
    }
    private sealed class Page(A[] values, A value) : Summary(value) { internal A[] Values => values; }

    private readonly Shared<T> source;
    private readonly Summary root;
    private readonly Func<T, A> project;
    private readonly Func<A, A, A> combine;
    private readonly Func<T, T, bool> equivalent;
    public A Value => root.Value;
    public FoldStats Stats { get; }

    public static Fold<T, A> Capture(Shared<T> source, Func<T, A> project, Func<A, A, A> combine,
        Func<T, T, bool> equivalent) => new(source, project, combine, equivalent, null);

    public Fold<T, A> Update(Shared<T> next) => new(next, project, combine, equivalent,
        next.Count == source.Count ? this : null);

    private Fold(Shared<T> source, Func<T, A> project, Func<A, A, A> combine,
        Func<T, T, bool> equivalent, Fold<T, A>? prior)
    {
        this.source = source;
        this.project = project;
        this.combine = combine;
        this.equivalent = equivalent;
        var work = new Work();
        root = Visit(source.Root, prior?.source.Root, prior?.root, ref work);
        Stats = new(work.Nodes, work.Skipped, work.Compared, work.Projected, work.Combined);
    }

    private struct Work { public int Nodes, Skipped, Compared, Projected, Combined; }

    private Summary Visit(Shared<T>.Node node, Shared<T>.Node? old, Summary? cached, ref Work work)
    {
        work.Nodes++;
        if (ReferenceEquals(node, old))
        {
            work.Skipped += node.Count;
            return cached!;
        }
        if (node is Shared<T>.Branch branch)
        {
            var previous = (Shared<T>.Branch?)old;
            var pair = (Pair?)cached;
            var left = Visit(branch.Left, previous?.Left, pair?.Left, ref work);
            var right = Visit(branch.Right, previous?.Right, pair?.Right, ref work);
            if (ReferenceEquals(left, pair?.Left) && ReferenceEquals(right, pair?.Right)) return pair!;
            work.Combined++;
            return new Pair(left, right, combine(left.Value, right.Value));
        }

        var page = (Shared<T>.Page)node;
        var before = (Shared<T>.Page?)old;
        var saved = (Page?)cached;
        int edit = before == null ? -1 : page.SingleEdit(before);
        int start = edit < 0 ? 0 : edit;
        int end = edit < 0 ? node.Count : edit + 1;
        work.Skipped += node.Count - (end - start);

        // Copy on first relevant change. A memo-only edit reuses the entire
        // aggregate tree, but the new Fold still carries the new input version.
        A[]? values = saved == null ? new A[node.Count] : null;
        for (int i = start; i < end; i++)
        {
            var item = page[i];
            if (before != null)
            {
                work.Compared++;
                if (equivalent(before[i], item)) continue;
            }
            values ??= (A[])saved!.Values.Clone();
            values[i] = project(item);
            work.Projected++;
        }
        if (values == null) return saved!;
        A aggregate = values.Length == 0 ? default : values[0];
        for (int i = 1; i < values.Length; i++)
        {
            aggregate = combine(aggregate, values[i]);
            work.Combined++;
        }
        return new Page(values, aggregate);
    }
}
