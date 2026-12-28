using System.Numerics;
using Field = Show.Field;

internal static class Checks
{
    static void Require(bool ok, string what, ulong input, ulong keep)
    {
        if (!ok) throw new Exception($"{what} for input {input} with keep {keep}");
    }

    // Independent oracle. Enumerate final states and, for each potential
    // envelope, every mixture of old and new fields, calling only the C# rule.
    static bool Safe(Show start, ulong free)
    {
        for (ulong subset = free; ; subset = (subset - 1) & free)
        {
            if (!Show.From(start.Enabled ^ (Field)subset).Valid) return false;
            if (subset == 0) return true;
        }
    }

    public static void Run()
    {
        const ulong all = (ulong)Field.All;
        var candidates = new List<ulong>();
        for (ulong bits = 0; bits <= all; bits++)
        for (ulong keep = 0; keep <= all; keep++)
        {
            var start = Show.From((Field)bits);
            Require((ulong)start.Enabled == bits, "round-trip", bits, keep);
            for (int query = 0; query < 3; query++)
            {
                candidates.Clear();
                int best = int.MaxValue;
                for (ulong mask = 0; mask <= all; mask++)
                {
                    if ((mask & keep) != 0) continue;
                    if (query == 2 ? !Safe(start, mask)
                                   : Show.From((Field)(bits ^ mask)).Valid != (query == 1)) continue;
                    int cost = (query == 2 ? -1 : 1) * BitOperations.PopCount(mask);
                    if (cost < best) { best = cost; candidates.Clear(); }
                    if (cost == best) candidates.Add(mask);
                }

                var (answer, common, union, count) = Summarize(start, (Field)keep, query);
                Require(count == (ulong)candidates.Count, $"query {query} count", bits, keep);
                if (count == 0) continue;
                Require(candidates.Contains(answer) &&
                    candidates.Aggregate((a,b) => a & b) == common &&
                    candidates.Aggregate((a,b) => a | b) == union, $"query {query} masks", bits, keep);
            }
        }
        int preparations = 0;
        for (ulong input = 0; input <= all; input++)
        for (ulong free = 0; free <= all; free++)
        for (ulong keep = 0; keep <= all; keep++)
        {
            if ((free & keep) != 0) continue;
            candidates.Clear();
            int best = int.MaxValue;
            for (ulong change = 0; change <= all; change++)
            {
                if ((change & (free | keep)) != 0 || !Safe(Show.From((Field)(input ^ change)), free)) continue;
                int cost = BitOperations.PopCount(change);
                if (cost < best) { best = cost; candidates.Clear(); }
                if (cost == best) candidates.Add(change);
            }
            var answer = Show.From((Field)input).Prepare((Field)free, (Field)keep);
            Require((answer?.Count ?? 0) == (ulong)candidates.Count, $"Prepare {free} count", input, keep);
            if (answer is { } a)
                Require(candidates.Contains(input ^ (ulong)a.Example.Enabled) &&
                    candidates.Aggregate((x,y) => x & y) == (ulong)a.MustChange &&
                    candidates.Aggregate((x,y) => x | y) == (ulong)a.MayChange, $"Prepare {free} masks", input, keep);
            preparations++;
        }
        Console.WriteLine($"All {preparations} preparations agree with enumeration.");
        Console.WriteLine($"Show: {Show.TestCount} tests. 64 inputs × 64 pin sets × 3 queries agree.");
    }

    static (ulong,ulong,ulong,ulong) Summarize(Show start, Field keep, int query)
    {
        if (query == 2)
            return start.Freedom(keep) is { } a
                ? ((ulong)a.Free, (ulong)a.Common, (ulong)a.Union, a.Count) : default;
        var result = query == 1 ? start.Repair(keep) : start.NearestFailure(keep);
        return result is { } r
            ? ((ulong)(start.Enabled ^ r.Example.Enabled), (ulong)r.MustChange, (ulong)r.MayChange, r.Count)
            : default;
    }
}
