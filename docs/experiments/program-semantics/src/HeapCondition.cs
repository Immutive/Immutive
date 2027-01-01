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
            // Overflows partition the input. In particular, a publication
            // may be present at only one exit. Never share a map across pairs.
            var relation = new ExitMatch(this, a, right, b, joint);
            accepted = budget.Or(accepted, relation.Compare(observe, allocations: false));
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

    // Bool and enum inputs also use HeapValue.Int. Check all linked declarations,
    // even when a branch or an earlier exception skips the read. The caller
    // still supplies the schema for fields that are absent from both summaries.
    private void CheckField(HeapSummary subject, DecisionDiagram budget)
    {
        if (Variable.Kind is not (HeapLocationKind.Static or HeapLocationKind.Field)) return;
        bool shared = Variable.Kind == HeapLocationKind.Static;
        string? name = Variable.Name;
        if (!shared && name != null && !name.Contains('.'))
            name = State.Types[Variable.ObjectId] + "." + name;
        var seen = new HashSet<HeapSummary>();
        void Visit(HeapSummary method)
        {
            budget.Charge();
            if (method.Body == null || !seen.Add(method)) return;
            foreach (var step in method.Body.Code)
            {
                budget.Charge();
                bool field = shared ? step.Op is HeapOp.Static or HeapOp.StaticAddress or HeapOp.StoreStatic
                    : step.Op is HeapOp.Field or HeapOp.FieldAddress or HeapOp.StoreField;
                if (field && step.Name == name && step.Type != "int")
                    throw new Unsupported($"Expected a declared Int32 field: {name}");
                if (!shared && step.Initializations is { Length: > 0 } copies)
                {
                    budget.Charge(copies.Length);
                    foreach (var copy in copies)
                        if (copy.Type != "int" && step.Type + "." + copy.Field == name)
                            throw new Unsupported($"Expected a declared Int32 field: {name}");
                }
            }
            foreach (var child in method.Calls.Values) Visit(child);
        }
        Visit(subject);
    }

    internal int Decide(HeapSummary subject, HeapProperty? property, HeapSummary? other, Observe? observe,
        DecisionDiagram budget)
    {
        Validate();
        CheckField(subject, budget);
        if (other != null) CheckField(other, budget);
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

/// <summary>Necessary and sufficient within Domain, Filter and recorded assumptions.
/// Verdict asks whether every admitted input is accepted. A counterexample
/// is always inside the domain. An empty domain satisfies this vacuously.</summary>
public sealed class HeapCondition
{
    public HeapSummary Subject { get; }
    public HeapSummary? Other { get; }
    public HeapDomain Domain { get; }
    /// <summary>Also retain the predicate's version and initialization assumptions.</summary>
    public HeapInputFilter? Filter { get; }
    /// <summary>Admitted Int32 values, counted once regardless of the number of tuples.</summary>
    public ulong? DomainCount { get; }
    public bool? IsVacuous => DomainCount.HasValue ? DomainCount == 0 : null;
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
        HeapSummary? other, Observe? observe, AnalysisOptions options, CancellationToken token,
        HeapInputFilter? filter)
    {
        Filter = filter;
        (Subject, Domain, Property, Other, Observations) = (subject, domain, property, other, observe);
        var d = new DecisionDiagram(options, token);
        try
        {
            d.Charge();
            var selection = HeapSelection.Bind(filter, d);
            int root = selection.Accept(d, domain.Decide(subject, property, other, observe, d));
            var output = d.Export(root, 32);
            int? rejected = null;
            if (root != selection.Root)
            {
                ulong[] example = [0];
                d.Satisfy(selection.Exclude(d, root), example);
                rejected = unchecked((int)example[0]);
            }
            d.Charge(0);
            DomainCount = selection.Count;
            (Root, Nodes, Count, Counterexample) = (output.Root, output.Nodes, (ulong)output.Count, rejected);
        }
        catch (Exception e) when (e is Unsupported or OverflowException) { Reason = e.Message; }
        Work = d.Work;
    }

    /// <summary>True for admitted inputs satisfying the query. False outside the filter.</summary>
    public bool Accepts(int value) => Root is int id
        ? DecisionReader.Contains(id, Nodes, unchecked((uint)value)) : throw new InvalidOperationException(Reason);
}

public sealed partial class HeapSummary
{
    public HeapCondition InferPrecondition(HeapProperty property, HeapDomain domain,
        AnalysisOptions? options = null, CancellationToken token = default, HeapInputFilter? filter = null) =>
        new(this, domain, property, null, null, options ?? Options, token, filter);

    public HeapCondition SubstitutionCondition(HeapSummary other, HeapDomain domain,
        Observe observations = Observe.All, AnalysisOptions? options = null, CancellationToken token = default,
        HeapInputFilter? filter = null)
    {
        ArgumentNullException.ThrowIfNull(other);
        if (observations == 0 || (observations & ~Observe.All) != 0)
            throw new ArgumentOutOfRangeException(nameof(observations));
        return new(this, domain, null, other, observations, options ?? Options, token, filter);
    }
}
