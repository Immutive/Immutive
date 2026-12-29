// Each command supplies just (position, new bit). No access to any previous copy.
// A bit is essential iff two words differing there alone can give different answers.
// Set every other bit to the common context of that witness. Any two states differing
// at this bit become distinguishable. Conversely all nonessential bits can be set to zero.
internal static class Overwrite
{
    public static System.Collections.BitArray Essential(Window rule, int length)
    {
        var (scan, start) = rule.Scanner();
        int n = scan.Count;
        if (n > 64) throw new NotSupportedException("Prefix set needs more than one ulong.");
        int Next(int s, int bit) => scan.Move(s, bit).Next;

        // All scanner states reachable by a prefix of EXACTLY i bits.
        var prefix = new List<ulong> { 1UL << start };
        while (prefix.Count < length)
        {
            ulong more = 0;
            for (int s = 0; s < n; s++)
                if ((prefix[^1] & (1UL << s)) != 0)
                    more |= (1UL << Next(s, 0)) | (1UL << Next(s, 1));
            if (more == prefix[^1]) break;
            prefix.Add(more);
        }

        // colors[x] != colors[y] iff SOME common suffix of the remaining length
        // distinguishes x and y. Only the final view is observed inside this scan.
        int[] colors = Enumerable.Range(0, n).Select(i => scan.View(i) ? 1 : 0).ToArray();
        var changed = new int[n];
        var ids = new Dictionary<(int, int), int>();
        var keep = new System.Collections.BitArray(length);
        bool stable = false;
        for (int i = length - 1; i >= 0; i--)
        {
            ulong before = prefix[Math.Min(i, prefix.Count - 1)];
            for (int s = 0; s < n; s++)
                if ((before & (1UL << s)) != 0 && colors[Next(s, 0)] != colors[Next(s, 1)])
                {
                    keep[i] = true;
                    break;
                }
            if (stable) continue;
            ids.Clear();
            for (int s = 0; s < n; s++)
            {
                var key = (colors[Next(s, 0)], colors[Next(s, 1)]);
                ids.TryAdd(key, ids.Count);
                changed[s] = ids[key];
            }
            stable = changed.AsSpan().SequenceEqual(colors);
            (changed, colors) = (colors, changed);
        }
        return keep;
    }

    public static void Run()
    {
        static void Require(bool test)
        {
            if (!test) throw new InvalidOperationException("Wrong overwrite equivalence.");
        }

        // Independent oracle: minimize the complete command graph, including every initial word.
        const int n = 7;
        var words = Enumerable.Range(0, 1 << n).ToArray();
        var commands = Enumerable.Range(0, 2 * n).ToArray();
        static (int, bool) Set(int w, int a)
        {
            int bit = 1 << (a / 2);
            return ((a & 1) == 1 ? w | bit : w & ~bit, false);
        }
        for (int mask = 0; mask < 256; mask++)
        {
            bool Match(ReadOnlySpan<bool> w) =>
                (mask & (1 << ((w[0] ? 1 : 0) + (w[1] ? 2 : 0) + (w[2] ? 4 : 0)))) != 0;
            bool View(int word)
            {
                for (int i = 0; i <= n - 3; i++)
                    if ((mask & (1 << ((word >> i) & 7))) != 0) return true;
                return false;
            }
            var oracle = Observation.Compile(words, commands, View, Set);
            var needed = Essential(new Window(3, Match), n);
            int keep = 0;
            for (int i = 0; i < n; i++) if (needed[i]) keep |= 1 << i;
            Require(oracle.Table.Count == 1 << int.PopCount(keep));
            foreach (int word in words) Require(oracle.Map[word] == oracle.Map[word & keep]);
        }

        var plan = Observation.Compile(words, commands,
            word => Enumerable.Range(0, 4).Any(i => ((word >> i) & 15) == 15), Set);
        Require(plan.Table.Count == 128 && plan.Distinguish(0, 1) is [3, 5, 7]);

        static int Count(System.Collections.BitArray bits)
        {
            int count = 0;
            for (int i = 0; i < bits.Length; i++) if (bits[i]) count++;
            return count;
        }
        const int million = 1_000_000;
        int all = Count(Essential(new Window(4, w => !w.Contains(false)), million));
        int middle = Count(Essential(new Window(4, w => w[1]), million));
        int none = Count(Essential(new Window(4, w => true), million));
        Require(all == million && middle == million - 3 && none == 0);
        Console.WriteLine($"Overwrite: 256 rules x 128 initial words, empty vs first free: set 2,3,4 free. " +
            $"1M essential bits (four consecutive / second in window / constant): {all} / {middle} / {none}.");
    }
}
