using System.Numerics;

// Independent of Z3 and the state-bound calculation. Enumerate every labelled
// table, including unreachable rows, so smaller implementations are covered.
internal static class Census
{
    public static void Run(int[][] table, string[] suite, string[] unrestricted)
    {
        int n = table.Length, cap = 2 * n - 1, total = unrestricted.Sum(w => w.Length);
        if (n is not (2 or 3) || total is < 1 or > 10)
            throw new InvalidDataException("Outside the small census budget.");

        // Heap numbering: 1 = reset, 2*i = append A, 2*i+1 = append B.
        int limit = 2 << Math.Max(cap, total);
        int[] expected = new int[limit], reached = new int[limit];
        for (int i = 2; i < limit; i++)
        {
            int[] row = table[expected[i / 2] / 2];
            int j = 2 * (i % 2);
            expected[i] = 2 * row[j] + row[j + 1];
        }

        int count = 1, equivalent = 0;
        int[] edges = new int[2 * n];
        foreach (int _ in edges) count *= edges.Length;
        var failures = new HashSet<BigInteger>();
        byte[] bytes = new byte[limit / 8];
        for (int code = 0; code < count; code++)
        {
            int digits = code;
            for (int j = 0; j < edges.Length; j++)
            {
                edges[j] = digits % edges.Length; // 2 * target + reply
                digits /= edges.Length;
            }
            if (Equivalent(table, edges)) { equivalent++; continue; }
            Array.Clear(bytes);
            for (int i = 2; i < limit; i++)
            {
                int parent = reached[i / 2];
                int edge = parent < 0 ? -1 : edges[2 * parent + i % 2];
                // An intermediate failure also fails every extension.
                if (edge < 0 || edge % 2 != expected[i] % 2)
                {
                    reached[i] = -1;
                    bytes[i / 8] |= (byte)(1 << (i % 8));
                }
                else reached[i] = edge / 2;
            }
            failures.Add(new BigInteger(bytes, isUnsigned: true));
        }
        var capped = Verify(failures, cap, suite);
        // No cheaper suite, or tie on total steps, can have a longer word.
        var free = Verify(failures, total, unrestricted);
        Console.WriteLine($"census states={n} tables={count} equivalent={equivalent} " +
            $"detected={count - equivalent} cappedSteps={capped.Steps} cappedCases={capped.Cases} " +
            $"freeSteps={free.Steps} freeCases={free.Cases}");
    }

    static bool Equivalent(int[][] table, int[] edges)
    {
        var seen = new HashSet<(int, int)>();
        var pending = new Stack<(int, int)>();
        pending.Push((0, 0));
        while (pending.TryPop(out var pair))
        {
            if (!seen.Add(pair)) continue;
            var (left, right) = pair;
            for (int i = 0; i < 2; i++)
            {
                int edge = edges[2 * right + i];
                if (edge % 2 != table[left][2 * i + 1]) return false;
                pending.Push((table[left][2 * i], edge / 2));
            }
        }
        return true;
    }

    static (int Steps, int Cases) Verify(HashSet<BigInteger> failures, int depth, string[] suite)
    {
        int limit = 2 << depth;
        var selected = BigInteger.Zero;
        foreach (string word in suite)
        {
            if (word.Length == 0 || word.Length > depth || word.Any(c => c != 'A' && c != 'B'))
                throw new InvalidDataException("Invalid test word.");
            int i = word.Aggregate(1, (prefix, c) => 2 * prefix + (c - 'A'));
            selected |= BigInteger.One << i;
        }
        if (failures.Any(row => (row & selected).IsZero))
            throw new InvalidDataException("A non-equivalent implementation passed.");

        // Each row lists all words exposing one implementation. A smaller
        // row implies a larger row containing it, so keep minimal sets only.
        var keep = new List<BigInteger>();
        var mask = (BigInteger.One << limit) - 1;
        foreach (var row in failures.Select(r => r & mask).Distinct().OrderBy(BigInteger.PopCount))
            if (!keep.Any(k => (k & row) == k)) keep.Add(row);

        var hits = new BigInteger[limit];
        for (int i = 2; i < limit; i++)
            for (int j = 0; j < keep.Count; j++)
                if (!(keep[j] & (BigInteger.One << i)).IsZero) hits[i] |= BigInteger.One << j;

        // Every solution must choose some word that hits the first remaining
        // row. Recurse on exactly the rows still uncovered by that choice.
        var memo = new Dictionary<BigInteger, (int, int)>();
        (int Steps, int Cases) Best(BigInteger left)
        {
            if (left.IsZero) return (0, 0);
            if (memo.TryGetValue(left, out var value)) return value;
            var first = left & -left;
            var best = (int.MaxValue, int.MaxValue);
            for (int i = 2; i < limit; i++)
            {
                if ((hits[i] & first).IsZero) continue;
                var rest = Best(left & ~hits[i]);
                var cost = (BitOperations.Log2((uint)i) + rest.Steps, 1 + rest.Cases);
                if (cost.CompareTo(best) < 0) best = cost;
            }
            return memo[left] = best;
        }
        var optimum = Best((BigInteger.One << keep.Count) - 1);
        if (optimum != (suite.Sum(w => w.Length), suite.Length))
            throw new InvalidDataException($"Suite cost differs from optimum {optimum}.");
        return optimum;
    }
}
