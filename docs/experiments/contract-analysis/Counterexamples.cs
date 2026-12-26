// No fixtures, expected outcomes or application-specific SMT queries enter the search.
// These are total predicates over three Int32 values. Only the two reviewed record
// shapes accepted by IntegerSource.Read can supply the axes and expressions here.
internal sealed class Counterexamples : IDisposable
{
    internal readonly record struct Point(int X, int Y, int Z)
    {
        public override string ToString() => $"({X}, {Y}, {Z})";
    }

    private readonly Solver solver = new();
    private readonly IntegerSource contract;
    private readonly IntegerSource.Check replay;
    public void Dispose() => solver.Dispose();

    internal Counterexamples(IntegerSource source)
    {
        contract = source;
        try
        {
            replay = source.CompileCheck();
            solver.Run("""
                (set-option :timeout 2000)
                (define-fun add32 ((l Int) (r Int)) Int
                    (- (mod (+ l r 2147483648) 4294967296) 2147483648))
                """);
            // Start from the type domain. Applying [Range] here would hide violations.
            foreach (var axis in source.Axes)
                solver.Run($"(declare-const {axis} Int) (assert (<= (- 2147483648) {axis} 2147483647))");
            RequireNonempty(source, replay);
        }
        catch { solver.Dispose(); throw; }
    }

    // null means UNSAT for this query only. UNKNOWN, timeouts and replay
    // mismatches stop the experiment, never returning a negative result.
    private Point? Find(string condition)
    {
        var axes = contract.Axes;
        var value = solver.Point(condition, axes[0], axes[1], axes[2]);
        return value is { } p ? new Point(p.First, p.Second, p.Third) : null;
    }

    private void RequireNonempty(IntegerSource model, IntegerSource.Check check)
    {
        if (Find(model.Formula) is not { } point)
            throw new InvalidOperationException($"Empty contract: {model.Name}");
        if (!check(point.X, point.Y, point.Z, out var errors) || errors.Count != 0)
            throw new InvalidOperationException($"Feasible input failed replay: {point}");
    }

    internal Dictionary<string, Point?> Isolate()
    {
        var results = new Dictionary<string, Point?>();
        foreach (var target in contract.Clauses)
        {
            var constraints = contract.Clauses.Select(c =>
                ReferenceEquals(c, target) ? $"(not {c.Expression})" : c.Expression);
            var witness = Find($"(and {string.Join(' ', constraints)})");
            if (witness is { } p &&
                (replay(p.X, p.Y, p.Z, out var errors) || errors is not [var error] ||
                 error.Code != target.Code || !error.Members.SequenceEqual(target.Targets)))
                throw new InvalidOperationException($"Isolated violation failed replay: {target.Label} {p}");
            results.Add(target.Label, witness);
        }
        return results;
    }

    internal (Point? Lost, Point? Gained) Compare(IntegerSource next)
    {
        if (contract.Name != next.Name || !contract.Axes.SequenceEqual(next.Axes))
            throw new NotSupportedException("Different input shapes.");
        var after = next.CompileCheck();
        RequireNonempty(next, after);
        Point? Difference(IntegerSource accepted, IntegerSource rejected,
            IntegerSource.Check accept, IntegerSource.Check reject)
        {
            var witness = Find($"(and {accepted.Formula} (not {rejected.Formula}))");
            if (witness is { } p &&
                (!accept(p.X, p.Y, p.Z, out var left) || left.Count != 0 ||
                 reject(p.X, p.Y, p.Z, out var right) || right.Count == 0))
                throw new InvalidOperationException($"Difference failed replay: {p}");
            return witness;
        }
        return (Difference(contract, next, replay, after), Difference(next, contract, after, replay));
    }
}
