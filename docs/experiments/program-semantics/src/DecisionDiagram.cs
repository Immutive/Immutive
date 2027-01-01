using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace Immutive.SemanticsAnalysis;

// One ordered, reduced Boolean decision diagram manager per query. Integer
// handles are meaningful only in that manager. 0 and 1 are the terminals.
internal sealed partial class DecisionDiagram(AnalysisOptions options, CancellationToken token, bool lowFirst = false,
    Action<int>? sharedBudget = null)
{
    private enum Gate { And, Or, Xor }
    private readonly record struct Branch(int Variable, int Low, int High);
    private readonly List<Branch> nodes = [new(int.MaxValue, 0, 0), new(int.MaxValue, 1, 1)];
    // In low-first mode the root exposes the lowest dependency. Retain
    // the highest too, without changing the common high-first node layout.
    private readonly List<int>? highest = lowFirst ? [-1, -1] : null;
    private readonly Dictionary<Branch, int> unique = [];
    private readonly Dictionary<(Gate, int, int), int> computed = [];
    private readonly long started = Stopwatch.GetTimestamp();

    internal int Count => nodes.Count - 2;
    internal long Work { get; private set; }

    internal void Charge(int cost = 1)
    {
        sharedBudget?.Invoke(cost);
        token.ThrowIfCancellationRequested();
        if ((Work += cost) > options.WorkLimit) throw new Unsupported("Work limit");
        if (options.TimeLimit is { } limit && Stopwatch.GetElapsedTime(started) >= limit)
            throw new Unsupported("Time limit");
    }

    private int Make(int variable, int low, int high)
    {
        if (low == high) return low;
        var branch = new Branch(variable, low, high);
        if (unique.TryGetValue(branch, out int existing)) return existing;
        Charge();
        int id = nodes.Count;
        unique.Add(branch, id);
        nodes.Add(branch);
        if (highest != null)
            highest.Add(Math.Max(variable, Math.Max(highest[low], highest[high])));
        return id;
    }

    private int Variable(int index) => Make(index, 0, 1);
    internal int And(int x, int y) => Apply(Gate.And, x, y);
    internal int Or(int x, int y) => Apply(Gate.Or, x, y);
    internal int Xor(int x, int y) => Apply(Gate.Xor, x, y);
    internal int Not(int x) => x < 2 ? x ^ 1 : Xor(x, 1);

    private int Apply(Gate gate, int x, int y)
    {
        Charge();
        if (x > y) (x, y) = (y, x);
        if (x == y) return gate == Gate.Xor ? 0 : x;
        if (x == 0) return gate == Gate.And ? 0 : y;
        if (x == 1 && gate != Gate.Xor) return gate == Gate.And ? y : 1;
        var key = (gate, x, y);
        if (computed.TryGetValue(key, out int result)) return result;
        if (!RuntimeHelpers.TryEnsureSufficientExecutionStack()) throw new Unsupported("Decision depth");
        var a = nodes[x];
        var b = nodes[y];
        int v = Math.Min(a.Variable, b.Variable);
        int low = Apply(gate, a.Variable == v ? a.Low : x, b.Variable == v ? b.Low : y);
        int high = Apply(gate, a.Variable == v ? a.High : x, b.Variable == v ? b.High : y);
        result = Make(v, low, high);
        computed.Add(key, result);
        return result;
    }

    // Interleave arguments at each bit, most significant first. The carry
    // into bit i is then a shared suffix of the higher output diagrams.
    // With a variable shift, visit the low selector bits early. Reading
    // data first would distinguish exponentially many pending bit patterns.
    private int Order(int bit) => lowFirst ? bit : 63 - bit;
    internal int Input(int parameter, int bit, int arity) => Variable(Order(bit) * arity + parameter);

    // If a low output depends on a higher input, compare the upper bits
    // first. Ignore the shift selector itself when looking for movement
    // of data from higher bits. This affects cost, never the predicate.
    internal bool HighFirst(int[] left, int[] right, int arity)
    {
        if (arity == 0) return false;
        Charge(left.Length);
        int start = !lowFirst ? 0 : left.Length == 32 ? 5 : 6;
        for (int i = start; i < left.Length; i++)
        {
            if (left[i] == right[i] || (!lowFirst && (left[i] < 2 || right[i] < 2))) continue;
            int top = highest != null
                ? Math.Max(highest[left[i]], highest[right[i]])
                : Math.Min(nodes[left[i]].Variable, nodes[right[i]].Variable);
            if (Order(top / arity) > i) return true;
        }
        return false;
    }

    internal void Satisfy(int root, ulong[] inputs)
    {
        if (root == 0) throw new Unsupported("Infeasible witness");
        while (root != 1)
        {
            Charge();
            var n = nodes[root];
            if (n.Low != 0) { root = n.Low; continue; }
            inputs[n.Variable % inputs.Length] |= 1UL << Order(n.Variable / inputs.Length);
            root = n.High;
        }
    }
}
