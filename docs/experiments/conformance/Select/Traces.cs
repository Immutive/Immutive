// Paths use one letter per alphabet index. Each successful edge records the
// complete output of that step. Null means the requested input did not occur.
internal sealed class Traces<A, R> where A : struct, Enum where R : struct
{
    public A[] Alphabet { get; }
    public int Depth { get; }
    public Dictionary<string, R> Outputs { get; } = new(StringComparer.Ordinal);
    public string[][] Access { get; }
    public Dictionary<string, string> Canonical { get; }
    public string[] Transitions { get; }
    public string[] All { get; }

    public Traces(int depth, Func<Func<A, R?>> reset)
    {
        Alphabet = Enum.GetValues<A>();
        if (depth < 1 || Alphabet.Length is < 1 or > 26 || Alphabet.Distinct().Count() != Alphabet.Length)
            throw new ArgumentException("Invalid horizon or alphabet.");
        Depth = depth;
        var codes = Enumerable.Range(0, Alphabet.Length).Select(i => (char)('A' + i)).ToArray();
        var nodes = new List<string> { "" };
        for (int i = 0; i < nodes.Count; i++)
        {
            string p = nodes[i];
            if (p.Length == depth) continue;
            foreach (var c in codes)
            {
                var run = reset();
                for (int j = 0; j < p.Length; j++)
                    if (!Equals(run(Alphabet[p[j] - 'A']), Outputs[p[..(j + 1)]]))
                        throw new InvalidOperationException("Non-reproducible prefix");
                if (run(Alphabet[c - 'A']) is not { } result) continue;
                Outputs.Add(p + c, result);
                nodes.Add(p + c);
            }
        }

        // #334. Compare only within a layer, including availability. Totalize
        // undefined moves with a distinct reply and a self-loop for refinement.
        var partition = Observation.Compile<string, char, int, Answer<R>>(
            nodes.ToArray(), codes, p => p.Length,
            (p, c) => Outputs.TryGetValue(p + c, out var r) ? (p + c, new(r)) : (p, new(null)));
        var representatives = new Dictionary<int, string>();
        Canonical = new(StringComparer.Ordinal);
        for (int i = 0; i < nodes.Count; i++)
        {
            representatives.TryAdd(partition.Map[i], nodes[i]);
            Canonical.Add(nodes[i], representatives[partition.Map[i]]);
        }
        Access = Enumerable.Range(0, depth + 1)
            .Select(d => representatives.Values.Where(p => p.Length == d).Order(StringComparer.Ordinal).ToArray())
            .ToArray();
        Transitions = Outputs.Keys.Where(w => Canonical[w[..^1]] == w[..^1]).ToArray();
        All = Outputs.Keys.ToArray();
    }

    public IEnumerable<string> Suffixes(string prefix) => All
        .Where(w => w.Length > prefix.Length && w.StartsWith(prefix, StringComparison.Ordinal))
        .Select(w => w[prefix.Length..]);

    public IEnumerable<string> Common(int depth) => Suffixes(Access[depth][0])
        .Where(w => Access[depth].All(p => Outputs.ContainsKey(p + w)));

    public bool Separates(string x, string y, string w)
    {
        for (int i = 1; i <= w.Length; i++)
        {
            if (!Outputs.TryGetValue(x + w[..i], out var a) || !Outputs.TryGetValue(y + w[..i], out var b))
                return false;
            if (!a.Equals(b)) return true;
        }
        return false;
    }

    public static string[] Maximal(IEnumerable<string> required)
    {
        var paths = required.ToHashSet(StringComparer.Ordinal);
        foreach (var w in paths.ToArray())
            for (int j = 0; j < w.Length; j++) paths.Remove(w[..j]);
        return paths.Order(StringComparer.Ordinal).ToArray();
    }
}

internal readonly record struct Answer<T>(T? Value) where T : struct;
