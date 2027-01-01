namespace Immutive.SemanticsAnalysis;

/// <summary>Restrict the selected Int32 input to one exact outcome of a
/// predicate, assuming its recorded prerequisites. This selects a set of
/// entry values. It does not execute the predicate before the heap method.</summary>
public sealed class HeapInputFilter
{
    public PredicateSummary Predicate { get; }
    public PredicateOutcome Outcome { get; }

    public HeapInputFilter(PredicateSummary predicate, PredicateOutcome outcome = PredicateOutcome.True)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        if (!Enum.IsDefined(outcome)) throw new ArgumentOutOfRangeException(nameof(outcome));
        (Predicate, Outcome) = (predicate, outcome);
    }
}

// A single input diagram per query, shared by all original argument tuples.
// Never complement an accepted set outside the chosen domain.
internal readonly record struct HeapSelection(int Root, ulong Count)
{
    internal static HeapSelection Bind(HeapInputFilter? filter, DecisionDiagram d)
    {
        if (filter == null) return new(1, 1UL << 32);
        if (!filter.Predicate.Complete) throw new Unsupported($"Input predicate: {filter.Predicate.Reason}");
        if (filter.Predicate.Kind != WordKind.Int32) throw new Unsupported("Expected an Int32 input predicate");
        var set = filter.Predicate.Condition(filter.Outcome);
        return new(d.ImportUnary(set.Root, set.Nodes), checked((ulong)set.Count));
    }

    internal int Accept(DecisionDiagram d, int condition) => Root == 1 ? condition : d.And(Root, condition);

    // 'accepted' is already a subset of Root. Both are reduced in this manager.
    internal int Exclude(DecisionDiagram d, int accepted) =>
        Root == accepted ? 0 : Root == 1 ? d.Not(accepted) : d.And(Root, d.Not(accepted));
}
