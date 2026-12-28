using System.Numerics;

// A set of equally cheap masks, represented only by the information we expose.
// 63 inputs at most, so even counting all masks would fit in a ulong.
internal readonly record struct Best(ulong One, ulong Common, ulong Union, ulong Count)
{
    internal Best Add(ulong bit) => new(One | bit, Common | bit, Union | bit, Count);

    internal static Best Choose(Best a, Best b)
    {
        if (a.Count == 0) return b;
        if (b.Count == 0) return a;
        int difference = BitOperations.PopCount(a.One) - BitOperations.PopCount(b.One);
        if (difference != 0) return difference < 0 ? a : b;
        return new(Math.Min(a.One, b.One), a.Common & b.Common, a.Union | b.Union, a.Count + b.Count);
    }
}

internal readonly record struct Decision(ulong Bit, int Off, int On, int Both)
{
    // Each forbidden pair needs one endpoint changed (repair) or one safe
    // endpoint held constant (freedom). All ambiguous pairs are independent.
    internal static Best Pairs(ulong input, ulong keep, ulong free, bool freedom,
                               ulong low, int distance, ulong invert)
    {
        ulong bad = input ^ invert; // a 1 now denotes the forbidden value
        ulong exposed = freedom ? ~(keep & ~bad) : bad | free;
        ulong blocked = freedom ? bad : keep | free;
        ulong need = low & exposed & (exposed >> distance);
        ulong forcedLow = need & (blocked >> distance);
        ulong forcedHigh = need & blocked;
        if ((forcedLow & forcedHigh) != 0) return default;
        ulong required = forcedLow | (forcedHigh << distance);
        ulong ties = need & ~(forcedLow | forcedHigh);
        return new(required | ties, required, required | ties | (ties << distance),
            1UL << BitOperations.PopCount(ties));
    }

    // true/false minimize flips to the requested outcome. null minimizes the
    // additional fields to freeze so that EVERY remaining combination is valid.
    internal static Best Solve(Decision[] tests, int root, ulong input, ulong keep, bool? target, ulong free = 0)
    {
        int size = tests.Length + 2;
        Span<Best> dp = size <= 256 ? stackalloc Best[size] : new Best[size];
        int goal = target is false ? 0 : 1;
        dp[goal] = new(0, 0, 0, 1);
        dp[1 - goal] = default;
        for (int i = 0; i < tests.Length; i++)
        {
            var t = tests[i];
            bool on = (input & t.Bit) != 0;
            Best same = dp[on ? t.On : t.Off];
            // Preparation chooses one context that works for every future setting.
            dp[i + 2] = (free & t.Bit) != 0 ? dp[t.Both]
                : (keep & t.Bit) != 0 ? same
                : target.HasValue ? Best.Choose(same, dp[on ? t.Off : t.On].Add(t.Bit))
                : Best.Choose(dp[t.Both], same.Add(t.Bit));
        }
        return dp[root];
    }
}
