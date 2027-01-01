using System.Collections.Immutable;

namespace Immutive.SemanticsAnalysis;

/// <summary>An exact nonempty disjunction of whole argument lists on one
/// immutable heap. Repeated cases do not affect existential or universal queries.</summary>
public sealed record HeapAlternatives(HeapState State, ImmutableArray<ImmutableArray<HeapValue>> Cases)
{
    internal void Validate(DecisionDiagram budget)
    {
        budget.Charge();
        if (State == null || Cases.IsDefaultOrEmpty) throw new Unsupported("Expected input heap and cases");
        budget.Charge(Cases.Length);
        for (int i = 0; i < Cases.Length; i++)
        {
            var args = Cases[i];
            if (args.IsDefault) throw new Unsupported($"Case {i}: missing argument list");
            budget.Charge(args.Length);
        }
    }
}

/// <summary>Occurrence in the successful accesses of entire runs, including
/// exceptional exits and the prefix and period of a proven infinite run.</summary>
public enum HeapFrequency { Unknown, Never, Sometimes, Always }

/// <summary>Keep outcomes paired with their inputs. Projections of separate
/// places cannot be recombined into evidence of a joint post-state.</summary>
public sealed class HeapJoin
{
    public HeapSummary Subject { get; }
    public HeapAlternatives Inputs { get; }
    public bool Complete => Reason == null;
    public string? Reason { get; }
    public long Work { get; }
    public ImmutableArray<HeapResult> Cases { get; } = [];

    internal HeapJoin(HeapSummary subject, HeapAlternatives inputs, AnalysisOptions options, CancellationToken token)
    {
        (Subject, Inputs) = (subject, inputs);
        var budget = new DecisionDiagram(options, token);
        try
        {
            inputs.Validate(budget);
            var results = ImmutableArray.CreateBuilder<HeapResult>(inputs.Cases.Length);
            foreach (var args in inputs.Cases)
            {
                var result = new HeapMachine(subject, inputs.State, args, budget).Evaluate();
                if (!result.Complete) throw new Unsupported($"Case {results.Count}: {result.Reason}");
                results.Add(result);
            }
            budget.Charge(0);
            Cases = results.MoveToImmutable();
        }
        catch (Unsupported e) { Reason = e.Message; }
        Work = budget.Work;
    }

    /// <summary>How often runs read this external location at least once.</summary>
    public HeapFrequency Reads(HeapLocation location) => Frequency(location, false);
    /// <summary>How often runs write this external location at least once.</summary>
    public HeapFrequency Writes(HeapLocation location) => Frequency(location, true);

    private HeapFrequency Frequency(HeapLocation location, bool write)
    {
        if (!Complete) return HeapFrequency.Unknown;
        bool some = false, all = true;
        foreach (var result in Cases)
        {
            bool hit = result.Effects.Any(e => e.External && e.Location == location && e.Write == write);
            some |= hit;
            all &= hit;
            if (some && !all) return HeapFrequency.Sometimes;
        }
        return all ? HeapFrequency.Always : HeapFrequency.Never;
    }

    /// <summary>Final values at one external integer location across selected
    /// finite exits. Empty if none exit this way. Null for an invalid location,
    /// an incomplete query or a field without an explicit integer on a selected exit.</summary>
    public ImmutableHashSet<int>? PostValues(HeapLocation location, HeapOutcome? outcome = null)
    {
        if (outcome is not (null or HeapOutcome.Returned or HeapOutcome.Threw))
            throw new ArgumentOutOfRangeException(nameof(outcome));
        if (!Complete) return null;
        var state = Inputs.State;
        bool element = location.Kind == HeapLocationKind.Element;
        if (element)
        {
            if (state.Types.GetValueOrDefault(location.ObjectId) != "int[]" ||
                (uint)location.Index >= state.Length(location.ObjectId)) return null;
        }
        else if (location.Kind != HeapLocationKind.Static &&
            (location.Kind != HeapLocationKind.Field || !state.Types.ContainsKey(location.ObjectId))) return null;
        var values = ImmutableHashSet.CreateBuilder<int>();
        foreach (var result in Cases)
        {
            if (result.Diverges || outcome.HasValue && result.Outcome != outcome) continue;
            if (element) values.Add(result.After.Element(location.ObjectId, location.Index));
            else if (result.After.Data.TryGetValue(location, out var value) && value.IsInteger)
                values.Add(value.Integer);
            else return null;
        }
        return values.ToImmutable();
    }
}

public sealed partial class HeapSummary
{
    public HeapJoin EvaluateAlternatives(HeapAlternatives inputs, AnalysisOptions? options = null,
        CancellationToken token = default) => new(this, inputs, options ?? Options, token);
}
