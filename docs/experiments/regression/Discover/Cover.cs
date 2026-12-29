// Positive additive costs, independent tests, no shared setup. Keep the cheapest
// representative of each exact set of defects, including its reproducible input.
internal sealed record Candidate<T>(int Mask, int Cost, T Test);
internal sealed record Suite<T>(int Cost, Candidate<T>[] Cases);

internal static class Cover
{
    public static Suite<T> Minimum<T>(int defects, IEnumerable<Candidate<T>> candidates)
    {
        // Exact set cover is exponential in the number of independent goals.
        if (defects is < 1 or > 16) throw new ArgumentOutOfRangeException(nameof(defects));
        int size = 1 << defects;
        var cheapest = new Candidate<T>?[size];
        int available = 0;
        foreach (var c in candidates)
        {
            if ((uint)c.Mask >= size || c.Cost <= 0) throw new ArgumentException("Invalid coverage or cost.");
            if (c.Mask == 0) continue;
            available |= c.Mask;
            if (cheapest[c.Mask] is not { } old || c.Cost < old.Cost) cheapest[c.Mask] = c;
        }
        if (available != size - 1) throw new MissingCoverage((size - 1) ^ available);

        var best = new Suite<T>?[size];
        best[0] = new(0, []);
        foreach (var item in cheapest)
        {
            if (item is null) continue;
            // Descend so a strict superset written here is never read in this round.
            for (int mask = size - 1; mask >= 0; mask--)
            {
                if (best[mask] is not { } prior) continue;
                int next = mask | item.Mask;
                if (next == mask) continue;
                int cost = checked(prior.Cost + item.Cost);
                if (best[next] is { } known &&
                    (known.Cost, known.Cases.Length).CompareTo((cost, prior.Cases.Length + 1)) <= 0) continue;
                best[next] = new(cost, [..prior.Cases, item]);
            }
        }
        return best[^1] ?? throw new InvalidOperationException("Missing complete cover.");
    }
}

internal sealed class MissingCoverage(int mask) : Exception($"Uncovered defects, bit mask {mask}")
{
    public int Missing => mask;
}
