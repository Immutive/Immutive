using System.Runtime.CompilerServices;

namespace Interning;

// Ordered expression DAG. Only this adapter has access to the shallow key.
internal sealed class Expression(int symbol, Expression? left = null, Expression? right = null)
    : IInternable<Expression>
{
    public int Symbol { get; } = symbol;
    public Expression? Left { get; } = left;
    public Expression? Right { get; } = right;

    public override bool Equals(object? other) => throw new InvalidOperationException("Unexpected V comparison");
    public override int GetHashCode() => throw new InvalidOperationException("Unexpected V hash");

    readonly struct Key(int symbol, Expression? a, Expression? b, Expression? source = null) : IKey<Expression>
    {
        public int Hash
        {
            get
            {
#if COUNT_VISITS
                Hashes++;
#endif
                return HashCode.Combine(symbol, RuntimeHelpers.GetHashCode(a!), RuntimeHelpers.GetHashCode(b!));
            }
        }
        public bool Matches(Expression x)
        {
#if COUNT_VISITS
            Comparisons++;
#endif
            return x.Symbol == symbol && ReferenceEquals(x.Left, a) && ReferenceEquals(x.Right, b);
        }
        public Expression Build() => source != null && Matches(source) ? source : new(symbol, a, b);
    }

#if COUNT_VISITS
    internal static long Hashes, Comparisons;
#endif

    // Local worklist and identity memo. A pending vertex encountered again is a back edge.
    public static Expression Normalize(InterningContext c, Expression value)
    {
        if (value.Left == null && value.Right == null)
            return c.GetOrAdd<Expression, Key>(new(value.Symbol, null, null, value));
        var memo = new Dictionary<Expression, Expression?>(ReferenceEqualityComparer.Instance);
        var stack = new Stack<(Expression Item, bool Complete)>();
        stack.Push((value, false));
        while (stack.TryPop(out var frame))
        {
            var x = frame.Item;
            if (frame.Complete)
            {
                var a = x.Left == null ? null : memo[x.Left];
                var b = x.Right == null ? null : memo[x.Right];
                memo[x] = c.GetOrAdd<Expression, Key>(new(x.Symbol, a, b, x));
            }
            else if (memo.TryAdd(x, null))
            {
                stack.Push((x, true));
                if (x.Right != null) stack.Push((x.Right, false));
                if (x.Left != null) stack.Push((x.Left, false));
            }
            else if (memo[x] == null) throw new NotSupportedException("Cyclic graph");
        }
        return memo[value]!;
    }

    public static Expression CreateInterned(InterningContext context, int symbol,
        Expression? left = null, Expression? right = null) =>
        Join(context, symbol, Bind(context, left), Bind(context, right)).Value!;

    // Short-lived proof of origin used only while building bottom-up. Never stored in a node.
    internal readonly struct Bound
    {
        private readonly InterningContext? origin;
        internal Expression? Value { get; }

        private Bound(InterningContext c, Expression? value) => (origin, Value) = (c, value);
        internal static Bound From(InterningContext c, Expression? raw) =>
            new(c, raw == null ? null : c.Intern(raw));
        private Expression? In(InterningContext c) =>
            Value == null || ReferenceEquals(origin, c) ? Value : c.Intern(Value);

        internal static Bound Join(InterningContext c, int symbol, Bound a, Bound b) =>
            new(c, c.GetOrAdd<Expression, Key>(new(symbol, a.In(c), b.In(c))));
    }

    internal static Bound Bind(InterningContext c, Expression? value) => Bound.From(c, value);
    internal static Bound Join(InterningContext c, int symbol, Bound a = default, Bound b = default) =>
        Bound.Join(c, symbol, a, b);
}
