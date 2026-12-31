namespace Immutive.SemanticsAnalysis;

/// <summary>A client-defined abstraction of exhaustive exit cases. Join must cover both operands.
/// No client result is installed in the proof engine.</summary>
public interface IExitDomain<T>
{
    T Abstract(Exit exit);
    T Join(T left, T right);
}

public static class Composition
{
    public static T Project<T>(this Summary summary, IExitDomain<T> domain)
    {
        if (!summary.Complete) throw new InvalidOperationException(summary.Reason);
        return summary.Exits.Select(domain.Abstract).Aggregate(domain.Join);
    }

    /// <summary>Sufficient test for absence of conflicting cell accesses in two invocations.
    /// Both argument lists use the same cell ID space. An overlap is inconclusive.</summary>
    public static Finding CheckDisjointAccess(this Summary left, int[] leftCells, Summary right, int[] rightCells)
    {
        if (!left.Complete || !right.Complete) return new(Verdict.Unknown, Reason: left.Reason ?? right.Reason);
        if (leftCells.Length != left.ByRef.Length || rightCells.Length != right.ByRef.Length)
            throw new ArgumentException("Expected a cell map for each signature.");
        static Dictionary<int, bool> Footprint(Summary summary, int[] ids)
        {
            int[] aliases = Summary.Canonical(summary.ByRef, ids);
            var footprint = new Dictionary<int, bool>();
            foreach (var e in summary.Exits.Where(e => e.Cells.SequenceEqual(aliases)))
            foreach (var access in e.Accesses)
            {
                int cell = ids[access.Parameter];
                footprint[cell] = access.Write || footprint.GetValueOrDefault(cell);
            }
            return footprint;
        }
        var other = Footprint(right, rightCells);
        foreach (var (cell, write) in Footprint(left, leftCells))
            if (other.TryGetValue(cell, out bool otherWrite) && (write || otherWrite))
                return new(Verdict.Unknown, Reason: $"Potential conflict on cell {cell}");
        return new(Verdict.Proved);
    }
}
