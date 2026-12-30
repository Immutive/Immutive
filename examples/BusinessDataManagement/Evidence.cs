namespace BusinessDataManagement;

// A bit represents an affirmative observation. Probe a pure predicate, never
// the user or the write path. Extra approvals must preserve acceptance.
internal sealed class Evidence
{
    private readonly bool[] accepted;
    internal IReadOnlyList<int> Minimal { get; }

    private Evidence(bool[] accepted, List<int> minimal) =>
        (this.accepted, Minimal) = (accepted, minimal.AsReadOnly());

    internal static Evidence Infer(int count, Func<int, bool> accepts)
    {
        // Exhaustive inference doubles per fact. Cap a single rule at 256 probes.
        if (count is < 0 or > 8) throw new ArgumentOutOfRangeException(nameof(count));
        ArgumentNullException.ThrowIfNull(accepts);
        var table = Enumerable.Range(0, 1 << count).Select(accepts).ToArray();
        var minimal = new List<int>();
        for (int mask = 0; mask < table.Length; mask++)
        {
            bool smaller = false;
            for (int bit = 1; bit <= mask; bit <<= 1)
                if ((mask & bit) != 0 && table[mask ^ bit]) smaller = true;
            if (smaller && !table[mask])
                throw new ArgumentException("Acceptance must be monotone in positive evidence.", nameof(accepts));
            if (!smaller && table[mask]) minimal.Add(mask);
        }
        return new(table, minimal);
    }

    // Projection for a finite ordered domain. A human choice grants a
    // single permission. Keep the first witness per permission and refuse
    // to silently treat joint approval as a single grant.
    internal static IEnumerable<(T Value, int Cost)> Best<T>(IEnumerable<T> preferred,
        int[] costs, Func<T, int, bool> accepts)
    {
        var seen = new HashSet<int>();
        foreach (var value in preferred)
        {
            foreach (int mask in Infer(costs.Length, flags => accepts(value, flags)).Minimal)
            {
                if (mask == 0 || (mask & (mask - 1)) != 0)
                    throw new InvalidOperationException("Expected one explicit permission per choice.");
                if (seen.Add(mask)) yield return (value, costs[System.Numerics.BitOperations.TrailingZeroCount(mask)]);
            }
        }
    }

    internal bool Sufficient(int yes)
    {
        if ((uint)yes >= accepted.Length) throw new ArgumentOutOfRangeException(nameof(yes));
        return accepted[yes];
    }

    internal bool Relevant(int bit, int yes, int denied)
    {
        if (bit <= 0 || bit >= accepted.Length || (bit & (bit - 1)) != 0)
            throw new ArgumentOutOfRangeException(nameof(bit));
        if ((uint)denied >= accepted.Length) throw new ArgumentOutOfRangeException(nameof(denied));
        if ((yes & denied) != 0) throw new ArgumentException("Conflicting observations.", nameof(denied));
        if (Sufficient(yes) || ((yes | denied) & bit) != 0) return false;

        // A proof may become redundant after observing yes. The bit must
        // still be indispensable in at least one compatible completion.
        foreach (int proof in Minimal)
            if ((proof & denied) == 0 && (proof & bit) != 0 && !accepted[yes | (proof ^ bit)])
                return true;
        return false;
    }
}
