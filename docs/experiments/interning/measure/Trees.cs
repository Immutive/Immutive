using Node = Interning.Expression;
using System.Runtime.CompilerServices;
using Child = Interning.Expression.Bound;

namespace Interning;

// Full structural lookups, even for distinct parents with already shared children.
// This control never assumes the input children are in the same scope.
internal readonly record struct Parts(int Symbol, Node? Left, Node? Right)
{
    internal Node Build() => new(Symbol, Left, Right);
    internal static Parts Of(Node value) => new(value.Symbol, value.Left, value.Right);
}

internal sealed class Deep(bool shortcut = false) : IEqualityComparer<Node>, IAlternateEqualityComparer<Parts, Node>
{
#if COUNT_VISITS
    internal static long Hashes, Comparisons;
#endif
    public bool Equals(Node? x, Node? y) =>
        (shortcut && ReferenceEquals(x, y)) || (x == null || y == null ? x == y : Equals(Parts.Of(x), y));

    public bool Equals(Parts k, Node v)
    {
#if COUNT_VISITS
        Comparisons++;
#endif
        return k.Symbol == v.Symbol && Equals(k.Left, v.Left) && Equals(k.Right, v.Right);
    }
    public int GetHashCode(Node x) => GetHashCode(Parts.Of(x));
    public int GetHashCode(Parts k)
    {
#if COUNT_VISITS
        Hashes++;
#endif
        return HashCode.Combine(k.Symbol, k.Left == null ? 0 : GetHashCode(k.Left),
            k.Right == null ? 0 : GetHashCode(k.Right));
    }
    public Node Create(Parts k) => k.Build();
}

// Hand-specialized control. This private table is only fed nodes built in the
// same table, so the direct children are already canonical on every call.
internal sealed class Shallow : IEqualityComparer<Node>, IAlternateEqualityComparer<Parts, Node>
{
    public bool Equals(Node? x, Node? y) => ReferenceEquals(x,y) ||
        x != null && y != null && Equals(Parts.Of(x), y);
    public bool Equals(Parts k, Node x) => k.Symbol == x.Symbol &&
        ReferenceEquals(k.Left, x.Left) && ReferenceEquals(k.Right, x.Right);
    public int GetHashCode(Node x) => GetHashCode(Parts.Of(x));
    public int GetHashCode(Parts k) => HashCode.Combine(k.Symbol,
        RuntimeHelpers.GetHashCode(k.Left!), RuntimeHelpers.GetHashCode(k.Right!));
    public Node Create(Parts k) => k.Build();
}

// A bottom-up expression builder. Root ID determines the expression. Subtree classes
// can repeat even when no root repeats. Reuse is a separate input property.
internal sealed class Trees
{
    private readonly string method;
    private readonly int depth, arity, classes, reuse;
    private readonly HashSet<Node>? all;
    private readonly InterningContext? context;
    private readonly Dictionary<(int, int), (Child Child, Node? Plain)>? cache;

    internal Trees(string method, int depth, int arity, int classes, int reuse)
    {
        (this.method, this.depth, this.arity, this.classes, this.reuse) = (method, depth, arity, classes, reuse);
        if (method is "full-pre" or "full-post") all = new(new Deep());
        if (method == "shallow") all = new(new Shallow());
        if (method is "strong" or "weak" or "normalize")
            context = method == "weak" ? InterningContext.CreateWeak() : InterningContext.CreateStrong();
        if (reuse > 0) cache = new();
    }

    private Node Lookup(Parts parts)
    {
        if (method is "full-pre" or "shallow")
        {
            var alt = all!.GetAlternateLookup<Parts>();
            lock (all) if (alt.TryGetValue(parts, out var hit)) return hit;
        }
        var x = parts.Build();
        lock (all!)
        {
            if (all.TryGetValue(x, out var winner)) return winner;
            all.Add(x);
            return x;
        }
    }

    private (Child Child, Node? Plain) Build(int symbol, int level)
    {
        var save = cache != null && level == depth - 1 && ((symbol - 1) % (2 * classes)) * 100 < reuse * 2 * classes;
        if (save && cache!.TryGetValue((symbol,level), out var found)) return found;
        (Child Child, Node? Plain) a = default, b = default;
        if (level > 1)
        {
            var id = level == depth ? symbol % classes : symbol;
            a = Build(2 * id + 1, level - 1);
            if (arity == 2) b = Build(2 * id + 2, level - 1);
        }
        (Child Child, Node? Plain) result;
        if (method is "strong" or "weak")
            result = (Node.Join(context!, symbol, a.Child, b.Child), null);
        else
        {
            var parts = new Parts(symbol, a.Plain, b.Plain);
            result = (default, all == null ? parts.Build() : Lookup(parts));
        }
        if (save) cache![(symbol,level)] = result;
        return result;
    }

    public Node Make(int id)
    {
        var value = Build(id, depth);
        var root = value.Plain ?? value.Child.Value!;
        return method == "normalize" ? context!.Intern(root) : root;
    }

    // Independent postcondition: recover each symbol from the root ID and edge path.
    // The same (remaining height, symbol) denotes the same subtree for this workload.
    internal static int Verify(object[] roots, int count, int depth, int arity, int classes, bool canonical)
    {
        var nodes = new Dictionary<Node, (int Height, int Symbol)>(ReferenceEqualityComparer.Instance);
        var representatives = new Dictionary<(int, int), Node>();
        void Visit(Node? x, int height, int expected)
        {
            if (x == null || x.Symbol != expected) throw new Exception("Unexpected node");
            if (canonical && !representatives.TryAdd((height,expected), x) &&
                !ReferenceEquals(representatives[(height,expected)], x)) throw new Exception("Two representatives");
            if (!nodes.TryAdd(x, (height, expected)))
            {
                if (nodes[x] != (height, expected)) throw new Exception("Different subtrees were merged");
                return;
            }
            if (height == 1)
            {
                if (x.Left != null || x.Right != null) throw new Exception("Expected leaf");
                return;
            }
            int seed = height == depth ? expected % classes : expected;
            Visit(x.Left, height - 1, seed * 2 + 1);
            if (arity == 2) Visit(x.Right, height - 1, seed * 2 + 2);
            else if (x.Right != null) throw new Exception("Expected unary");
        }
        for (int i = 0; i < roots.Length; ++i) Visit((Node)roots[i], depth, i % count);
        return nodes.Count;
    }
}
