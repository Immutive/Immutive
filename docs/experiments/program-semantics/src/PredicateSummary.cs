using System.Collections.Immutable;
using System.Numerics;

namespace Immutive.SemanticsAnalysis;

public enum PredicateOutcome { True, False, Overflow }

/// <summary>One exact preimage of a Boolean rule. Root 0 rejects, 1 accepts,
/// and other IDs index Nodes starting at 2. Count may be 2^64.</summary>
public sealed class PredicateCondition
{
    public TypeInitialization? RequiredInitialization { get; }
    public WordKind Kind { get; }
    public int Root { get; }
    public ImmutableArray<WordDecision> Nodes { get; }
    public UInt128 Count { get; }

    internal PredicateCondition(Body body, int root, ImmutableArray<WordDecision> nodes, UInt128 count) =>
        (RequiredInitialization, Kind, Root, Nodes, Count) = (body.RequiredInitialization, body.Kind, root, nodes, count);

    private void CheckType<T>()
    {
        if (!WordSummary.MatchesType<T>(Kind)) throw new ArgumentException($"Expected {Kind} input");
    }

    public bool Contains<T>(T input) where T : unmanaged, IBinaryInteger<T>
    {
        CheckType<T>();
        return DecisionReader.Contains(Root, Nodes, ulong.CreateTruncating(input));
    }

    /// <summary>A sample in this set under RequiredInitialization. It cannot discharge the premise.</summary>
    public bool TryGetExample<T>(out T input) where T : unmanaged, IBinaryInteger<T>
    {
        CheckType<T>();
        bool found = DecisionReader.TryExample(Root, Nodes, out ulong bits);
        input = T.CreateTruncating(bits);
        return found;
    }
}

/// <summary>Exact true, false and overflow sets under WordSummary.Assumptions and RequiredInitialization.
/// An incomplete result has no sets and cannot be used to admit or reject an input.</summary>
public sealed class PredicateSummary : ISemanticSummary
{
    private readonly PredicateCondition[] sets = [];
    public string Method { get; }
    /// <summary>When present, all outcomes assume prior successful type initialization.</summary>
    public TypeInitialization? RequiredInitialization { get; }
    public WordKind? Kind { get; }
    public string? Reason { get; }
    public bool Complete => Reason == null;
    public ImmutableArray<Dependency> Dependencies { get; } = [];
    public ImmutableArray<string> Locations { get; } = [];
    /// <summary>Derivation cost, excluding session lookup and binding.</summary>
    public long Work { get; }

    internal PredicateSummary(string method, string reason) => (Method, Reason) = (method, reason);

    private PredicateSummary(WordSummary relation, PredicateCondition[] sets, long work)
    {
        Method = relation.Method;
        Kind = relation.Kind;
        RequiredInitialization = relation.RequiredInitialization;
        Dependencies = relation.Dependencies;
        Locations = [.. relation.Exits.SelectMany(e => e.Trace).Distinct()];
        this.sets = sets;
        Work = work;
    }

    public UInt128 Count(PredicateOutcome outcome) => Condition(outcome).Count;

    public PredicateCondition Condition(PredicateOutcome outcome)
    {
        if (!Complete) throw new InvalidOperationException(Reason);
        if (!Enum.IsDefined(outcome)) throw new ArgumentOutOfRangeException(nameof(outcome));
        return sets[(int)outcome];
    }

    public PredicateOutcome Classify<T>(T input) where T : unmanaged, IBinaryInteger<T>
    {
        if (!Complete) throw new InvalidOperationException(Reason);
        for (int i = 0; i < sets.Length; i++)
            if (sets[i].Contains(input)) return (PredicateOutcome)i;
        throw new InvalidOperationException("Missing input");
    }

    internal static PredicateSummary Derive(Body body, bool il, AnalysisOptions options,
        CancellationToken token, Action<int> charge)
    {
        if (!body.Predicate || body.ByRef is not [false])
            throw new Unsupported("Expected a unary predicate");
        long work = 0;
        void Spend(int amount) { charge(amount); work += amount; }
        // Return nodes carry I4 values even when the argument is 64 bits.
        // Keep the intermediate relation private to this query.
        var relation = new WordInterpreter(body,
            op => throw new Unsupported($"{op.Location}: call in predicate"), Spend).Run(il);
        var d = new DecisionDiagram(options, token, relation.PreferLowBits, Spend);
        int width = body.Kind is WordKind.Int32 or WordKind.UInt32 ? 32 : 64;
        var input = new int[width];
        for (int i = 0; i < width; i++) input[i] = d.Input(0, i, 1);
        var circuit = new WordCircuit(d, relation.Nodes, [input]);
        int covered = 0, yes = 0, no = 0, fault = 0;
        foreach (var exit in relation.Exits)
        {
            d.Charge(exit.Trace.Length + 1);
            int guard = circuit.Guard(exit.Guard);
            if (guard == 0) continue;
            if (d.And(covered, guard) != 0) throw new Unsupported("Overlapping exits");
            covered = d.Or(covered, guard);
            if (exit.Result is not int index)
            {
                fault = d.Or(fault, guard);
                continue;
            }

            var value = circuit.Value(index);
            // Accept only canonical 0 and 1 on feasible paths. Do not map
            // arbitrary I4 values to bool by a nonzero test at the IL ret.
            if (value.Length != 32) throw new Unsupported("Expected I4 at Boolean return");
            for (int i = 1; i < value.Length; i++)
                if (value[i] != 0 && d.And(guard, value[i]) != 0)
                    throw new Unsupported($"{exit.Trace[^1]}: noncanonical Boolean result");
            yes = d.Or(yes, d.And(guard, value[0]));
            no = d.Or(no, d.And(guard, d.Not(value[0])));
        }
        if (covered != 1) throw new Unsupported("Incomplete exits");
        PredicateCondition Export(int root)
        {
            var (id, tests, count) = d.Export(root, width);
            return new(body, id, tests, count);
        }
        PredicateCondition[] sets = [Export(yes), Export(no), Export(fault)];
        if (sets.Aggregate((UInt128)0, (n, s) => n + s.Count) != UInt128.One << width)
            throw new Unsupported("Incomplete input partition");
        return new(relation, sets, work);
    }
}
