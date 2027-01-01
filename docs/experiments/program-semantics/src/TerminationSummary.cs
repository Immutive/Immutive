using System.Collections.Immutable;

namespace Immutive.SemanticsAnalysis;

public enum TerminationKind { Return, Overflow, Diverge }

/// <summary>A decision diagram over the argument's 32 raw bits.
/// 0 rejects, 1 accepts, and other IDs index Nodes starting at 2.</summary>
public sealed class TerminationCondition
{
    public int Root { get; }
    public ImmutableArray<WordDecision> Nodes { get; }
    public ulong Count { get; }

    internal TerminationCondition(int root, ImmutableArray<WordDecision> nodes, UInt128 count) =>
        (Root, Nodes, Count) = (root, nodes, checked((ulong)count));

    public bool Contains(int input)
    {
        int id = Root;
        while (id > 1)
        {
            var test = Nodes[id - 2];
            id = ((input >> test.Bit) & 1) == 0 ? test.Zero : test.One;
        }
        return id == 1;
    }

    public bool TryGetExample(out int input)
    {
        input = 0;
        int id = Root;
        while (id > 1)
        {
            var test = Nodes[id - 2];
            if (test.Zero != 0) id = test.Zero;
            else
            {
                input |= 1 << test.Bit;
                id = test.One;
            }
        }
        return id == 1;
    }
}

/// <summary>Exact unary input partition under WordSummary.Assumptions.
/// Unknown has no sets. Divergence is relative to this body, not a
/// statement about which inputs its callers supply.</summary>
public sealed class TerminationSummary : IConclusion
{
    private readonly TerminationCondition[] sets = [];
    public string Method { get; }
    public string? Reason { get; }
    public bool Complete => Reason == null;
    public ImmutableArray<Dependency> Dependencies { get; } = [];
    /// <summary>Source positions or IL offsets delimiting paths, including the entry.</summary>
    public ImmutableArray<string> CutPoints { get; } = [];
    /// <summary>Upper bound on backward jumps for any terminating execution.
    /// Null when no input terminates or the analysis is incomplete.</summary>
    public int? BackwardJumpBound { get; }
    /// <summary>Derivation cost, excluding session lookup and binding.</summary>
    public long Work { get; }

    internal TerminationSummary(string method, string reason) => (Method, Reason) = (method, reason);

    private TerminationSummary(Body body, bool il, TerminationCondition[] sets, ImmutableArray<string> cuts, int? bound, long work)
    {
        Method = body.Key;
        Dependencies = [new(body.Key, body.Version, il ? EvidenceKind.IL : EvidenceKind.Source)];
        this.sets = sets;
        CutPoints = cuts;
        BackwardJumpBound = bound;
        Work = work;
    }

    public ulong Count(TerminationKind kind) => Condition(kind).Count;

    public TerminationCondition Condition(TerminationKind kind)
    {
        if (!Complete) throw new InvalidOperationException(Reason);
        if (!Enum.IsDefined(kind)) throw new ArgumentOutOfRangeException(nameof(kind));
        return sets[(int)kind];
    }

    public TerminationKind Classify(int input)
    {
        if (!Complete) throw new InvalidOperationException(Reason);
        for (int i = 0; i < sets.Length; i++)
            if (sets[i].Contains(input)) return (TerminationKind)i;
        throw new InvalidOperationException("Missing input");
    }

    private sealed record Edge(int Guard, int Target, ImmutableArray<int> Update)
    {
        internal readonly Dictionary<int, int> Memo = [];
    }

    private readonly record struct Outcomes(int Normal, int Fault);

    internal static TerminationSummary Derive(Body body, bool il, AnalysisOptions options,
        CancellationToken token, Action<int> charge)
    {
        long work = 0;
        void Spend(int amount) { charge(amount); work += amount; }
        var interpreter = new WordInterpreter(body,
            op => throw new Unsupported($"{op.Location}: call in termination query"), Spend);
        var (nodes, paths) = interpreter.Segments();
        int arity = body.Locals + 1;
        var d = new DecisionDiagram(options, token, sharedBudget: Spend);
        var inputs = new int[arity][];
        for (int i = 0; i < arity; i++)
        {
            d.Charge(32);
            inputs[i] = new int[32];
            for (int bit = 0; bit < 32; bit++) inputs[i][bit] = d.Input(i, bit, arity);
        }
        var circuit = new WordCircuit(d, nodes, inputs);
        var steps = new Dictionary<int, List<Edge>>();
        foreach (var (pc, alternatives) in paths)
        {
            int covered = 0;
            var edges = steps[pc] = [];
            foreach (var t in alternatives)
            {
                d.Charge();
                int guard = circuit.Guard(t.Guard);
                if (guard == 0) continue;
                if (d.And(covered, guard) != 0) throw new Unsupported("Overlapping transitions");
                covered = d.Or(covered, guard);
                edges.Add(new(guard, t.Target, t.Update));
            }
            if (covered != 1) throw new Unsupported("Incomplete transitions");
        }

        // Backward reachability. At round k+1 exactly the executions
        // reaching each terminal in at most k backward jumps are included.
        var current = steps.Keys.ToDictionary(k => k, _ => new Outcomes());
        var next = new Dictionary<int, Outcomes>();
        int? bound = null;
        for (int round = 0; ; round++)
        {
            bool changed = false;
            foreach (var (pc, edges) in steps)
            {
                int normal = 0, fault = 0;
                foreach (var edge in edges)
                {
                    d.Charge();
                    if (edge.Target == WordInterpreter.Return) normal = d.Or(normal, edge.Guard);
                    else if (edge.Target == WordInterpreter.Overflow) fault = d.Or(fault, edge.Guard);
                    else
                    {
                        int Pre(int root) => root == 0 ? 0 : d.And(edge.Guard,
                            d.Substitute(root, arity, (slot, bit) => circuit.Value(edge.Update[slot])[bit], edge.Memo));
                        var target = current[edge.Target];
                        normal = d.Or(normal, Pre(target.Normal));
                        fault = d.Or(fault, Pre(target.Fault));
                    }
                }
                if (d.And(normal, fault) != 0) throw new Unsupported("Inconsistent outcomes");
                next[pc] = new(normal, fault);
                if (next[pc] == current[pc]) continue;
                changed = true;
                if (pc == 0) bound = round;
            }
            if (!changed) break;
            (next, current) = (current, next);
            // Every state already has a finite proof at entry. Other
            // cut points may contain unreachable states that take far
            // longer to converge. No complement is needed to classify them.
            var entry = current[0];
            if (entry.Normal == 1 || entry.Fault == 1 ||
                (entry.Normal != 0 && entry.Fault != 0 && d.Or(entry.Normal, entry.Fault) == 1))
                break;
        }

        // Restrict to the entry frame. Locals are zero on entry, even
        // when a backward edge later returns to the very first instruction.
        var entryMemo = new Dictionary<int, int>();
        int Initial(int root) => d.Substitute(root, arity,
            (slot, bit) => slot == 0 ? d.Input(0, bit, 1) : 0, entryMemo);
        int returns = Initial(current[0].Normal);
        int overflows = Initial(current[0].Fault);
        int diverges = d.Not(d.Or(returns, overflows));
        TerminationCondition Export(int root)
        {
            var (id, tests, count) = d.Export(root, 32);
            return new(id, tests, count);
        }
        TerminationCondition[] sets = [Export(returns), Export(overflows), Export(diverges)];
        if (sets.Aggregate((UInt128)0, (n, s) => n + s.Count) != (UInt128.One << 32))
            throw new Unsupported("Incomplete input partition");
        d.Charge(paths.Count);
        return new(body, il, sets, [.. paths.Keys.Select(pc => body.Code[pc].Location)],
            diverges == 1 ? null : bound, work);
    }
}
