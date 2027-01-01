using System.Collections.Immutable;
namespace Immutive.SemanticsAnalysis;

internal sealed partial class HeapMachine
{
    private List<WordNode>? expressions;
    private List<WordNode> Nodes => expressions ??= [new(WordOp.Input, 32)];
    private readonly List<(int Test, int Accesses, ImmutableDictionary<HeapLocation, Slot> Store)> overflows = [];

    private int Symbolic(Slot a, Slot b, bool add, bool check)
    {
        int Node(WordNode node)
        {
            budget.Charge();
            Nodes.Add(node);
            return Nodes.Count - 1;
        }
        int Number(Slot slot) => slot.Expression ??
            Node(new(WordOp.Constant, 32, Bits: unchecked((uint)slot.Value.Integer)));
        int left = Number(a), right = Number(b);
        if (check)
        {
            int test = Node(new(add ? WordOp.AddOverflowSigned : WordOp.SubtractOverflowSigned, 32, left, right));
            overflows.Add((test, accesses, writes));
        }
        return Node(new(add ? WordOp.Add : WordOp.Subtract, 32, left, right));
    }

    // Straight-line transfer has one continuing arm. Each overflow test cuts
    // off a disjoint prefix of the still-live inputs, sharing the store.
    private sealed record Exit(int Guard, Slot? Return, string? Error, int Count,
        ImmutableDictionary<HeapLocation, Slot> Store);
    private WordCircuit? circuit;
    // Construct after Apply, only if an observed value or guard needs bits.
    private WordCircuit Circuit => circuit ??=
        new(budget, [.. Nodes], [[.. Enumerable.Range(0, 32).Select(i => budget.Input(0, i, 1))]]);

    private List<Exit> Partition(bool trace)
    {
        captureTrace = trace;
        var (result, error) = Apply();
        if (allocated.Count != 0) throw new Unsupported("Symbolic allocation requires a fresh identity relation");
        var exits = new List<Exit>();
        int live = 1;
        foreach (var (test, count, store) in overflows)
        {
            budget.Charge();
            int overflow = Circuit.Value(test)[0];
            int fault = budget.And(live, overflow);
            if (fault != 0) exits.Add(new(fault, null, nameof(OverflowException), count, store));
            live = budget.And(live, budget.Not(overflow));
            if (live == 0) break;
        }
        if (live != 0) exits.Add(new(live, result, error, accesses, writes));
        return exits;
    }

    internal int Infer(HeapProperty property)
    {
        int accepted = 0;
        foreach (var exit in Partition(trace: false))
        {
            budget.Charge();
            bool holds = property switch
            {
                HeapProperty.NoException => exit.Error == null,
                HeapProperty.NoExternalWrite => firstWrite >= exit.Count,
                HeapProperty.NoExternalRead => firstRead >= exit.Count,
                _ => throw new ArgumentOutOfRangeException(nameof(property))
            };
            if (holds) accepted = budget.Or(accepted, exit.Guard);
        }
        return accepted;
    }

    private Slot Final(Exit exit, HeapLocation place)
    {
        if (exit.Store.TryGetValue(place, out var value)) return value;
        if (!entry.Data.TryGetValue(place, out var old))
        {
            if (place.Kind != HeapLocationKind.Element) throw new Unsupported($"Missing entry value for {place}");
            old = HeapValue.Int(0);
        }
        return Input(place, old);
    }

    internal int Agree(HeapSummary other, Observe observe)
    {
        if (!subject.Parameters.SequenceEqual(other.Parameters) || subject.ResultType != other.ResultType)
            throw new Unsupported("Different heap signatures");
        var right = new HeapMachine(other, entry, arguments, budget, variable);
        bool trace = observe.HasFlag(Observe.Accesses);
        var first = Partition(trace);
        var second = right.Partition(trace);
        int accepted = 0;
        foreach (var a in first)
        foreach (var b in second)
        {
            int joint = budget.And(a.Guard, b.Guard);
            if (joint == 0) continue;
            if (observe.HasFlag(Observe.Exception) && a.Error != b.Error) continue;
            if (observe.HasFlag(Observe.Return))
            {
                if ((a.Error == null) != (b.Error == null)) continue;
                if (a.Return != null && b.Return != null) Equal(a.Return, b.Return);
            }
            if (observe.HasFlag(Observe.Accesses))
            {
                if (a.Count != b.Count) continue;
                budget.Charge(a.Count);
                for (int i = 0; i < a.Count; i++)
                    if (effects[i].Location != right.effects[i].Location || effects[i].Write != right.effects[i].Write)
                    {
                        joint = 0;
                        break;
                    }
            }
            if (joint != 0 && observe.HasFlag(Observe.ExternalState))
            {
                budget.Charge(a.Store.Count + b.Store.Count);
                foreach (var location in a.Store.Keys.Union(b.Store.Keys))
                    Equal(Final(a, location), right.Final(b, location));
            }
            accepted = budget.Or(accepted, joint);

            void Equal(Slot x, Slot y)
            {
                if (!x.Expression.HasValue && !y.Expression.HasValue)
                {
                    if (x.Value != y.Value) joint = 0;
                    return;
                }
                if (!x.Value.IsInteger || !y.Value.IsInteger) throw new Unsupported("Different location types");
                var xs = x.Expression is int u ? Circuit.Value(u) : null;
                var ys = y.Expression is int v ? right.Circuit.Value(v) : null;
                for (int i = 0; i < 32 && joint != 0; i++)
                {
                    int leftBit = xs?[i] ?? (x.Value.Integer >> i & 1);
                    int rightBit = ys?[i] ?? (y.Value.Integer >> i & 1);
                    joint = budget.And(joint, budget.Not(budget.Xor(leftBit, rightBit)));
                }
            }
        }
        return accepted;
    }
}

public enum HeapProperty { NoException, NoExternalWrite, NoExternalRead }

/// <summary>Vary exactly one declared Int32 input across its entire range.
/// Everything else, including identities, nulls and sharing, stays fixed.</summary>
public sealed record HeapDomain(HeapState State, ImmutableArray<HeapValue> Arguments, HeapLocation Variable)
{
    internal void Validate()
    {
        if (State == null || Arguments.IsDefault) throw new Unsupported("Missing input heap or arguments");
        bool valid = Variable.Kind switch
        {
            HeapLocationKind.Argument => (uint)Variable.Index < Arguments.Length && Arguments[Variable.Index].IsInteger,
            HeapLocationKind.Element => State.Types.GetValueOrDefault(Variable.ObjectId) == "int[]" &&
                (uint)Variable.Index < State.Length(Variable.ObjectId),
            HeapLocationKind.Field or HeapLocationKind.Static => State.Data.TryGetValue(Variable, out var v) && v.IsInteger,
            _ => false
        };
        if (!valid) throw new Unsupported("Select an initialized Int32 argument, element or field");
    }

    internal int Decide(HeapSummary subject, HeapProperty? property, HeapSummary? other, Observe? observe,
        DecisionDiagram budget)
    {
        Validate();
        var engine = new HeapMachine(subject, State, Arguments, budget, Variable);
        return property.HasValue ? engine.Infer(property.Value) : engine.Agree(other!, observe!.Value);
    }

    public HeapResult Replay(HeapSummary method, int value) => Replay(method, value, method.Options);

    public HeapResult Replay(HeapSummary method, int value, AnalysisOptions options, CancellationToken token = default)
    {
        Validate();
        return Variable.Kind == HeapLocationKind.Argument
            ? method.Evaluate(State, [.. Arguments.SetItem(Variable.Index, HeapValue.Int(value))], options, token)
            : method.Evaluate(State.Set(Variable, HeapValue.Int(value)), [.. Arguments], options, token);
    }
}

/// <summary>Necessary and sufficient within Domain and HeapSummary.Assumptions.
/// Verdict asks whether all 2^32 values are accepted. Counterexample is a rejected input.</summary>
public sealed class HeapCondition
{
    public HeapSummary Subject { get; }
    public HeapSummary? Other { get; }
    public HeapDomain Domain { get; }
    public HeapProperty? Property { get; }
    public Observe? Observations { get; }
    public int? Root { get; }
    public ImmutableArray<WordDecision> Nodes { get; } = [];
    public ulong? Count { get; }
    public int? Counterexample { get; }
    public string? Reason { get; }
    public bool Complete => Reason == null;
    public Verdict Verdict => !Complete ? Verdict.Unknown : Counterexample == null ? Verdict.Proved : Verdict.Refuted;
    public long Work { get; }

    internal HeapCondition(HeapSummary subject, HeapDomain domain, HeapProperty? property,
        HeapSummary? other, Observe? observe, AnalysisOptions options, CancellationToken token)
    {
        (Subject, Domain, Property, Other, Observations) = (subject, domain, property, other, observe);
        var d = new DecisionDiagram(options, token);
        try
        {
            d.Charge();
            int root = domain.Decide(subject, property, other, observe, d);
            var output = d.Export(root, 32);
            int? rejected = null;
            if (root != 1)
            {
                ulong[] example = [0];
                d.Satisfy(d.Not(root), example);
                rejected = unchecked((int)example[0]);
            }
            d.Charge(0);
            (Root, Nodes, Count, Counterexample) = (output.Root, output.Nodes, (ulong)output.Count, rejected);
        }
        catch (Exception e) when (e is Unsupported or OverflowException) { Reason = e.Message; }
        Work = d.Work;
    }

    public bool Accepts(int value) => Root is int id
        ? DecisionReader.Contains(id, Nodes, unchecked((uint)value)) : throw new InvalidOperationException(Reason);
}

public sealed partial class HeapSummary
{
    public HeapCondition InferPrecondition(HeapProperty property, HeapDomain domain,
        AnalysisOptions? options = null, CancellationToken token = default) =>
        new(this, domain, property, null, null, options ?? Options, token);

    public HeapCondition SubstitutionCondition(HeapSummary other, HeapDomain domain,
        Observe observations = Observe.All, AnalysisOptions? options = null, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(other);
        if (observations == 0 || (observations & ~Observe.All) != 0)
            throw new ArgumentOutOfRangeException(nameof(observations));
        return new(this, domain, null, other, observations, options ?? Options, token);
    }
}
