using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

// Reduced ordered Boolean decision diagram. The order is chosen in Variable().
// 0 and 1 are terminal nodes. Build from C# operations, never invoke user code.
internal sealed class Diagram
{
    private readonly record struct Test(int Variable, int Off, int On);
    private readonly List<Test> nodes = [new(int.MaxValue, 0, 0), new(int.MaxValue, 1, 1)];
    // Exact variable support because Intern removes tests with identical children.
    private readonly List<ulong> support = [0, 0];
    private readonly Dictionary<Test, int> unique = [];
    private readonly Dictionary<(int, int, int), int> memo = [];

    // Rank by first occurrence in the formula. The public enum never moves.
    private readonly List<int> order = [];
    private int Variable(int parameter)
    {
#if DECLARATION_ORDER
        while (order.Count <= parameter) order.Add(order.Count);
#else
        if (!order.Contains(parameter)) order.Add(parameter);
#endif
        return Intern(order.IndexOf(parameter), 0, 1);
    }

    private int Intern(int variable, int off, int on)
    {
        if (off == on) return off;
        var key = new Test(variable, off, on);
        if (unique.TryGetValue(key, out int id)) return id;
        if (nodes.Count >= 32_768) throw new NotSupportedException("intermediate graph too large");
        unique.Add(key, nodes.Count);
        nodes.Add(key);
        support.Add((1UL << variable) | support[off] | support[on]);
        return nodes.Count - 1;
    }

    // Bit i of table is the result for i = 2*a + b.
    const int And = 0b1000, Or = 0b1110, Xor = 0b0110, Eq = 0b1001;

    private int Apply(int table, int a, int b)
    {
        if (a > b) (a, b) = (b, a); // All supported binary operators are commutative.
        if (b <= 1) return (table >> (2 * a + b)) & 1;
        if (table == And && (a <= 1 || a == b)) return a == 0 ? 0 : b;
        if (memo.TryGetValue((table, a, b), out int cached)) return cached;
        if (memo.Count >= 200_000) throw new NotSupportedException("too many combinations");
        var x = nodes[a];
        var y = nodes[b];
        int v = Math.Min(x.Variable, y.Variable);
        int off = Apply(table, x.Variable == v ? x.Off : a, y.Variable == v ? y.Off : b);
        int on  = Apply(table, x.Variable == v ? x.On  : a, y.Variable == v ? y.On  : b);
        return memo[(table, a, b)] = Intern(v, off, on);
    }

    internal int Read(IOperation? operation) => operation switch
    {
        ILiteralOperation { ConstantValue.Value: bool b } => b ? 1 : 0,
        IParameterReferenceOperation p => Variable(p.Parameter.Ordinal),
        IUnaryOperation { OperatorKind: UnaryOperatorKind.Not, OperatorMethod: null, IsLifted: false } u =>
            Apply(Xor, 1, Read(u.Operand)),
        IBinaryOperation { OperatorMethod: null, IsLifted: false } b => Apply(b.OperatorKind switch
        {
            BinaryOperatorKind.And or BinaryOperatorKind.ConditionalAnd => And,
            BinaryOperatorKind.Or or BinaryOperatorKind.ConditionalOr => Or,
            BinaryOperatorKind.ExclusiveOr or BinaryOperatorKind.NotEquals => Xor,
            BinaryOperatorKind.Equals => Eq,
            _ => throw new NotSupportedException(b.OperatorKind.ToString())
        }, Read(b.LeftOperand), Read(b.RightOperand)),
        _ => throw new NotSupportedException(operation?.Syntax.ToString() ?? "missing expression")
    };

    // Minimum unsigned public mask, independent of the internal variable order.
    // The invalid sentinel is larger than every assignment of up to 63 bits.
    internal ulong Witness(int root)
    {
        Dictionary<int, ulong> min = new() { [0] = ulong.MaxValue, [1] = 0 };
        ulong Visit(int id)
        {
            if (min.TryGetValue(id, out ulong known)) return known;
            var n = nodes[id];
            return min[id] = Math.Min(Visit(n.Off), Visit(n.On) | (1UL << order[n.Variable]));
        }
        return Visit(root);
    }

    // S(f,g)(d) iff for every x, f(x) == g(x XOR d).
    // A flip of the current bit swaps the two branches. A translation preserves
    // support, so distinct supports can never match. S(f,f) gives all
    // state-independent moves, including the identity, closed under XOR.
    internal int Symmetries(int root)
    {
        Dictionary<(int, int), int> seen = [];
        int Match(int a, int b)
        {
            if (a > b) (a, b) = (b, a); // each translation is its own inverse
            if (a <= 1) return a == b ? 1 : 0;
            var x = nodes[a];
            var y = nodes[b];
            if (support[a] != support[b]) return 0;
            if (seen.TryGetValue((a,b), out int known)) return known;
            if (seen.Count >= 200_000) throw new NotSupportedException("too many symmetry pairs");
            int same = Apply(And, Match(x.Off, y.Off), Match(x.On, y.On));
            int flip = Apply(And, Match(x.Off, y.On), Match(x.On, y.Off));
            return seen[(a,b)] = Intern(x.Variable, same, flip);
        }
        return Match(root, root);
    }

    // Recognize a conjunction of disjoint two-literal clauses in the reduced
    // graph, independent of spelling. At each pair exactly one valuation fails
    // and all other valuations reach the SAME suffix. Equal spacing in the
    // public mask lets two machine words describe every clause in parallel.
    internal (ulong Low, int Distance, ulong Invert)? Pairs(int id)
    {
        ulong low = 0, invert = 0;
        int distance = 0;
        while (id > 1)
        {
            var x = nodes[id];
            // The longer arm starts with the second variable of the pair.
            bool rejectOn = nodes[x.On].Variable < nodes[x.Off].Variable;
            var y = nodes[rejectOn ? x.On : x.Off];
            int rest = rejectOn ? x.Off : x.On;
            if (rest == 0 || y.Variable == int.MaxValue ||
                !((y.On == 0 && y.Off == rest) || (y.Off == 0 && y.On == rest))) return null;
            int a = order[x.Variable], b = order[y.Variable];
            if (distance != 0 && Math.Abs(a - b) != distance) return null;
            distance = Math.Abs(a - b);
            low |= 1UL << Math.Min(a, b);
            if (!rejectOn) invert |= 1UL << a;
            if (y.Off == 0) invert |= 1UL << b;
            id = rest;
        }
        return low == 0 ? null : (low, distance, invert);
    }

    // The third edge means "leave this variable free". It must satisfy BOTH
    // residual predicates with the same remaining choices. Reuse identical suffixes.
    internal (int Root, string[] Rows) Compile(int root)
    {
        Dictionary<int, int> index = new() { [0] = 0, [1] = 1 };
        List<string> rows = [];
        int Visit(int id)
        {
            if (index.TryGetValue(id, out int known)) return known;
            var n = nodes[id];
            int off = Visit(n.Off), on = Visit(n.On), both = Visit(Apply(And, n.Off, n.On));
            if (rows.Count >= 8192) throw new NotSupportedException("compiled graph exceeds 8192 tests");
            rows.Add($"new(1UL << {order[n.Variable]}, {off}, {on}, {both})");
            return index[id] = rows.Count + 1;
        }
        return (Visit(root), rows.ToArray());
    }
}
