using System.Collections.Immutable;

namespace Immutive.SemanticsAnalysis;

/// <summary>An exact set of Int32 inputs. Interpret it within its owning
/// condition's alternatives, selected variable and execution assumptions.</summary>
public sealed class HeapInputSet
{
    public int Root { get; }
    public ImmutableArray<WordDecision> Nodes { get; }
    public ulong Count { get; }
    public bool Accepts(int value) => DecisionReader.Contains(Root, Nodes, unchecked((uint)value));

    internal HeapInputSet(DecisionDiagram diagram, int root)
    {
        var output = diagram.Export(root, 32);
        (Root, Nodes, Count) = (output.Root, output.Nodes, (ulong)output.Count);
    }
}

/// <summary>A concrete integer and an original argument list. CaseIndex is zero-based.</summary>
public sealed class HeapWitness
{
    public int CaseIndex { get; }
    public int Value { get; }
    public HeapDomain Domain { get; }
    private readonly AnalysisOptions limits;
    /// <summary>Use a new budget with the original query limits unless overridden.</summary>
    public HeapResult Replay(HeapSummary method, AnalysisOptions? options = null, CancellationToken token = default) =>
        Domain.Replay(method, Value, options ?? limits, token);

    internal HeapWitness(int index, HeapDomain domain, DecisionDiagram diagram, int root, AnalysisOptions options)
    {
        limits = options;
        ulong[] sample = [0];
        diagram.Satisfy(root, sample);
        (CaseIndex, Domain, Value) = (index, domain, unchecked((int)sample[0]));
    }
}

/// <summary>Exact projections over the given disjunction. All requires every
/// tuple at the same integer, Any requires one tuple. Verdict asks whether
/// every admitted integer and tuple is accepted, vacuously true if none
/// are admitted. Incomplete queries expose neither set.</summary>
public sealed class HeapQuantifiedCondition
{
    public HeapSummary Subject { get; }
    public HeapSummary? Other { get; }
    public HeapAlternatives Inputs { get; }
    public HeapLocation Variable { get; }
    /// <summary>Also retain the predicate's version and initialization assumptions.</summary>
    public HeapInputFilter? Filter { get; }
    /// <summary>Admitted Int32 values, counted once regardless of the number of tuples.</summary>
    public ulong? DomainCount { get; }
    public bool? IsVacuous => DomainCount.HasValue ? DomainCount == 0 : null;
    public HeapProperty? Property { get; }
    public Observe? Observations { get; }
    public bool Complete => Reason == null;
    public string? Reason { get; }
    public long Work { get; }
    private readonly HeapInputSet? all, any;
    public HeapInputSet All => all ?? throw new InvalidOperationException(Reason);
    public HeapInputSet Any => any ?? throw new InvalidOperationException(Reason);
    public HeapWitness? Witness { get; }
    public HeapWitness? Counterexample { get; }
    public Verdict Verdict => !Complete ? Verdict.Unknown : Counterexample == null ? Verdict.Proved : Verdict.Refuted;

    internal HeapQuantifiedCondition(HeapSummary subject, HeapAlternatives inputs, HeapLocation variable,
        HeapProperty? property, HeapSummary? other, Observe? observe, AnalysisOptions options, CancellationToken token,
        HeapInputFilter? filter)
    {
        Filter = filter;
        (Subject, Inputs, Variable, Property, Other, Observations) = (subject, inputs, variable, property, other, observe);
        var d = new DecisionDiagram(options, token);
        int index = -1;
        try
        {
            inputs.Validate(d);
            var selection = HeapSelection.Bind(filter, d);
            int every = selection.Root, some = 0;
            HeapWitness? yes = null, no = null;
            for (index = 0; index < inputs.Cases.Length; index++)
            {
                // The selected place denotes the same bit vector in each
                // case. All other arguments travel as a tuple into both calls.
                var domain = new HeapDomain(inputs.State, inputs.Cases[index], variable);
                int root = selection.Accept(d, domain.Decide(subject, property, other, observe, d));
                every = d.And(every, root);
                some = d.Or(some, root);
                if (root != 0) yes ??= new(index, domain, d, root, options);
                if (root != selection.Root) no ??= new(index, domain, d, selection.Exclude(d, root), options);
            }
            var intersection = new HeapInputSet(d, every);
            var union = every == some ? intersection : new HeapInputSet(d, some);
            d.Charge(0);
            DomainCount = selection.Count;
            (all, any, Witness, Counterexample) = (intersection, union, yes, no);
        }
        catch (Exception e) when (e is Unsupported or OverflowException)
        {
            Reason = index >= 0 && index < inputs.Cases.Length ? $"Case {index}: {e.Message}" : e.Message;
        }
        Work = d.Work;
    }
}

public sealed partial class HeapSummary
{
    public HeapQuantifiedCondition InferPrecondition(HeapProperty property, HeapAlternatives inputs,
        HeapLocation variable, AnalysisOptions? options = null, CancellationToken token = default,
        HeapInputFilter? filter = null) =>
        new(this, inputs, variable, property, null, null, options ?? Options, token, filter);

    public HeapQuantifiedCondition SubstitutionCondition(HeapSummary other, HeapAlternatives inputs,
        HeapLocation variable, Observe observations = Observe.All, AnalysisOptions? options = null,
        CancellationToken token = default, HeapInputFilter? filter = null)
    {
        ArgumentNullException.ThrowIfNull(other);
        if (observations == 0 || (observations & ~Observe.All) != 0)
            throw new ArgumentOutOfRangeException(nameof(observations));
        return new(this, inputs, variable, null, other, observations, options ?? Options, token, filter);
    }
}
