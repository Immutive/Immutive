using System.Numerics;

internal sealed class Planner<A, R>(Traces<A, R> traces) where A : struct, Enum where R : struct
{
    // W-style control. Run the same identifying suffixes from every incoming
    // transition, using only inputs supported by every state in this layer.
    public string[] Uniform()
    {
        var required = new List<string>();
        for (int d = 1; d <= traces.Depth; d++)
        {
            var layer = traces.Access[d];
            var pairs = layer.SelectMany((x, i) => layer.Skip(i + 1).Select(y => (x, y))).ToArray();
            var suffixes = Cover.Solve(pairs.Length, d, traces.Common(d).Select(w =>
                (w, Mask(pairs.Length, i => traces.Separates(pairs[i].x, pairs[i].y, w)))));
            foreach (var p in traces.Transitions.Where(p => p.Length == d))
                foreach (var w in suffixes) required.Add(p + w);
        }
        return Traces<A, R>.Maximal(required);
    }

    // Relax the matching obligations at the other end of each pair. The
    // maximal transition prefixes are disjoint, so their optima add up to
    // a lower bound for this access set. Check the missing constraints later.
    public string[] Local()
    {
        var tests = new List<string>();
        foreach (var p in Traces<A, R>.Maximal(traces.Transitions))
        {
            var alternatives = Alternatives(p);
            var suffixes = Cover.Solve(alternatives.Length, p.Length, traces.Suffixes(p).Select(w =>
                (w, Mask(alternatives.Length, i => traces.Separates(p, alternatives[i], w)))));
            foreach (string w in suffixes) tests.Add(p + w);
        }
        return tests.ToArray();
    }

    static BigInteger Mask(int length, Func<int, bool> yes)
    {
        BigInteger bits = 0;
        for (int i = 0; i < length; i++)
            if (yes(i)) bits |= BigInteger.One << i;
        return bits;
    }

    string[] Alternatives(string p) => traces.Access[p.Length].Where(q => traces.Canonical[p] != q).ToArray();

    // Independently require every transition and a distinguishing continuation
    // actually tested on both sides of every pair, even away from the frontier.
    public IEnumerable<(string, string)> Missing(string[] tests)
    {
        var checkedWords = tests.SelectMany(w => Enumerable.Range(1, w.Length).Select(i => w[..i]))
            .ToHashSet(StringComparer.Ordinal);
        var continuations = checkedWords.SelectMany(w =>
            Enumerable.Range(1, w.Length - 1).Select(i => (Prefix: w[..i], Tail: w[i..])))
            .ToLookup(pair => pair.Prefix, pair => pair.Tail);
        foreach (var p in traces.Transitions)
        {
            if (!checkedWords.Contains(p)) yield return (p, "");
            foreach (var q in Alternatives(p))
                if (!continuations[p].Any(w => checkedWords.Contains(q + w) && traces.Separates(p, q, w)))
                    yield return (p, q);
        }
    }
}
