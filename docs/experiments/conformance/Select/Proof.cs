using System.Numerics;

// Check the certificate from the raw trace dictionary, independently of
// partition refinement, the planner's separation test and its cover search.
internal static class Proof
{
    public static void Check(Traces<Input, Observed> traces, string[] tests)
    {
        var futures = traces.Outputs.Keys.Append("").ToDictionary(
            p => p, _ => new Dictionary<string, Observed>(StringComparer.Ordinal), StringComparer.Ordinal);
        foreach (var (word, output) in traces.Outputs)
            for (int i = 0; i < word.Length; i++) futures[word[..i]].Add(word[i..], output);

        // A residual is the complete map from enabled nonempty suffixes to
        // the last output. Shorter suffixes carry every intermediate output.
        bool Equal(string a, string b) =>
            futures[a].Count == futures[b].Count &&
            futures[a].All(kv => futures[b].TryGetValue(kv.Key, out var o) && kv.Value == o);
        var representatives = new HashSet<string>(StringComparer.Ordinal);
        foreach (var layer in futures.Keys.GroupBy(p => p.Length))
        {
            var first = new List<string>();
            foreach (var word in layer.Order(StringComparer.Ordinal))
            {
                var access = first.FirstOrDefault(q => Equal(word, q));
                if (access == null) first.Add(word);
                if (traces.Canonical[word] != (access ?? word)) throw new InvalidOperationException("Wrong class");
            }
            if (!first.SequenceEqual(traces.Access[layer.Key])) throw new InvalidOperationException("Wrong access");
            representatives.UnionWith(first);
        }

        var checkedWords = new HashSet<string>(StringComparer.Ordinal);
        foreach (string test in tests)
        {
            if (!traces.Outputs.ContainsKey(test)) throw new InvalidOperationException("Invalid test");
            for (int i = 1; i <= test.Length; i++) checkedWords.Add(test[..i]);
        }
        var edges = traces.Outputs.Keys.Where(w => representatives.Contains(w[..^1])).ToArray();
        var inner = edges.SelectMany(w => Enumerable.Range(0, w.Length).Select(i => w[..i])).ToHashSet();
        int leaves = 0, steps = 0, cases = 0;
        foreach (string p in edges)
        {
            if (!checkedWords.Contains(p)) throw new InvalidOperationException($"Untested transition {p}");
            var others = representatives.Where(q => q.Length == p.Length && !Equal(p, q)).ToArray();
            bool Differs(string q, string s) =>
                futures[q].TryGetValue(s, out var o) && futures[p][s] != o;
            foreach (string q in others)
                if (!futures[p].Keys.Any(s => Differs(q, s) &&
                    checkedWords.Contains(p + s) && checkedWords.Contains(q + s)))
                    throw new InvalidOperationException($"No tested distinction for {p} and {q}");

            if (inner.Contains(p)) continue;
            leaves++;
            // Relax the need to also run the other end of each pair. The
            // case must start with p, so no case can pay for two such leaves.
            if (others.Length == 0)
            {
                steps += p.Length;
                cases++;
                continue;
            }
            var cheapest = new Dictionary<BigInteger, int>();
            foreach (var tail in futures[p].Keys)
            {
                BigInteger mask = 0;
                for (int j = 0; j < others.Length; j++)
                for (int n = 1; n <= tail.Length; n++)
                    if (Differs(others[j], tail[..n]))
                    {
                        mask |= BigInteger.One << j;
                        break;
                    }
                if (!mask.IsZero)
                    cheapest[mask] = Math.Min(cheapest.GetValueOrDefault(mask, int.MaxValue), p.Length + tail.Length);
            }

            // Enumerate all subset unions. For equal coverage, record the
            // cheapest cost and fewest cases as two independent minima.
            var best = new Dictionary<BigInteger, (int Steps, int Cases)> { [0] = (0, 0) };
            foreach (var (mask, cost) in cheapest)
            foreach (var (prior, bound) in best.ToArray())
            {
                var next = prior | mask;
                var candidate = (bound.Steps + cost, bound.Cases + 1);
                if (best.TryGetValue(next, out var old))
                    candidate = (Math.Min(old.Steps, candidate.Item1), Math.Min(old.Cases, candidate.Item2));
                best[next] = candidate;
            }
            var minimum = best[(BigInteger.One << others.Length) - 1];
            steps += minimum.Steps;
            cases += minimum.Cases;
        }
        Console.WriteLine($"certificate transitions={edges.Length} leaves={leaves} lowerSteps={steps} lowerCases={cases}");
        if (steps != tests.Sum(t => t.Length)) throw new InvalidOperationException("Lower bound not attained");
    }
}
