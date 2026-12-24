using Immutive.ValueCollections;

internal static class Bench
{
    public static void Run(string[] args)
    {
        int rounds = int.Parse(args[0]);
        if (rounds < 2 || args.Length != 2) throw new ArgumentException("Expected rounds and CSV path");
        using var csv = File.CreateText(args[1]);
        csv.WriteLine("n,source,operation,implementation,round,iterations,ns,allocated_B,live_B");
        foreach (int n in new[] { 64, 4096, 65536 })
        foreach (bool recipe in new[] { false, true })
            Compare(n, recipe, new Measure(csv, n, recipe ? "recipe" : "observed", rounds));
    }

    private static void Compare(int n, bool recipe, Measure measure)
    {
        // Observations have ties. A recipe guarantees distinct positions and fits Int32 here.
        int[] Generate()
        {
            var a = new int[n];
            for (int i = 0; i < n; i++) a[i] = 4 * i;
            return a;
        }
        int[] input = recipe ? Generate() : Enumerable.Range(0, n).Select(i => i / 3 * 4).ToArray();
        var random = new Random(83);
        int[] keys = Enumerable.Range(0, 1024).Select(i => input[random.Next(n)] + i % 2).ToArray();
        int[] expected = keys.Select(k => Array.FindIndex(input, v => v >= k)).Select(i => i < 0 ? n : i).ToArray();

        ValueArray<int> Values()
        {
            int[] owned = recipe ? Generate() : (int[])input.Clone();
            if (!recipe)
                for (int i = 1; i < n; i++)
                    if (owned[i] < owned[i - 1]) throw new ArgumentException();
            return ValueArray<int>.UnsafeMoveFrom(ref owned);
        }

        static int Search(ValueArray<int> a, int key)
        {
            int lo = 0, hi = a.Count;
            while (lo < hi)
            {
                int mid = lo + ((hi - lo) >> 1);
                if (a[mid] < key) lo = mid + 1;
                else hi = mid;
            }
            return lo;
        }

        // Same dispatch and collision checks as the proposed contract on an existing ValueArray.
        int CheckedSearch(ValueArray<int> a, int key, IComparer<int> order)
        {
            int lo = 0, hi = a.Count;
            while (lo < hi)
            {
                int mid = lo + ((hi - lo) >> 1);
                int c = order.Compare(a[mid], key);
                if (c == 0 && !a.ElementComparer.Equals(a[mid], key)) throw new ArgumentException();
                if (c < 0) lo = mid + 1;
                else hi = mid;
            }
            return lo;
        }
        var baseline = Values();
        var comparer = Comparer<int>.Default;
        for (int i = 0; i < keys.Length; i++)
            if (CheckedSearch(baseline, keys[i], comparer) != expected[i]) throw new InvalidOperationException("Comparer");
        measure.Add("lookup", "ArrayComparer", i => CheckedSearch(baseline, keys[i & 1023], comparer));

        void Register<T>(string name, Func<T> build, Func<T, int, int> lower, Func<T, int, bool> contains,
            Func<T, T> edit, int bytes) where T : class, IValueSequence<int>, IReadOnlyList<int>
        {
            T data = build(), twin = build();
            if (!data.SequenceEqual(input) || !data.Equals(twin) || data.GetHashCode() != twin.GetHashCode())
                throw new InvalidOperationException(name);
            IValueSequence<int> view = data;
            for (int i = 0; i < keys.Length; i++)
            {
                int index = expected[i];
                bool hit = index < n && input[index] == keys[i];
                if (lower(data, keys[i]) != index || contains(data, keys[i]) != hit || view.Contains(keys[i]) != hit)
                    throw new InvalidOperationException(name);
            }
            int[] changed = (int[])input.Clone();
            changed[0] = -1;
            if (!edit(data).SequenceEqual(changed) || data[0] != 0) throw new InvalidOperationException(name);

            bool IndexedEquals()
            {
                if (data.Count != twin.Count || !ReferenceEquals(data.ElementComparer, twin.ElementComparer)) return false;
                for (int i = 0; i < data.Count; i++)
                    if (!data.ElementComparer.Equals(data[i], twin[i])) return false;
                return true;
            }
            if (!IndexedEquals()) throw new InvalidOperationException(name);
            measure.Add("indexedEquals", name, _ => IndexedEquals() ? 1 : 0);
            measure.Live("live", name, () => build(), bytes);
            measure.Add("build", name, _ => { GC.KeepAlive(build()); return 1; });
            measure.Add("lookup", name, i => lower(data, keys[i & 1023]));
            measure.Add("total64", name, i =>
            {
                T current = build();
                int total = 0;
                for (int j = 0; j < 64; j++) total += lower(current, keys[(193 * i + j) & 1023]);
                return total;
            });
            // Last key: no early success near the start of the linear extension.
            measure.Add("containsLast", name, _ => contains(data, input[^1]) ? 1 : 0);
            measure.Add("sequenceContainsLast", name, _ => view.Contains(input[^1]) ? 1 : 0);
            measure.Add("edit", name, _ => edit(data)[0]);
            measure.Add("equals", name, _ => data.Equals(twin) ? 1 : 0);
            measure.Add("buildHash", name, _ => build().GetHashCode());
            measure.Add("cachedHash", name, _ => data.GetHashCode());
        }

        Register("ValueArray", Values, Search, (a, k) =>
        {
            int i = Search(a, k);
            return i < n && a[i] == k;
        }, a =>
        {
            if (a[1] < -1) throw new ArgumentException();
            return a.SetItem(0, -1);
        }, 4 * n);
        void Ordered(string name, Func<ValueSortedSequence<int>> create, int bytes) =>
            Register(name, create, (a, k) => a.LowerBound(k), (a, k) => a.Contains(k), a => a.SetItem(0, -1), bytes);
        Ordered("Stored", () => ValueSortedSequence<int>.FromSorted(recipe ? Generate() : input), 4 * n);
        if (recipe)
        {
            Ordered("Progression", () => ValueSortedSequence.Progression(0, 4, n), 48);
            // Formula-specific lower bound, only valid for these bounded keys and this step.
            for (int i = 0; i < keys.Length; i++)
                if ((keys[i] + 3) / 4 != expected[i]) throw new InvalidOperationException("Formula");
            measure.Add("lookup", "FixedStep", i => (keys[i & 1023] + 3) / 4);
        }
        measure.Run();
    }
}
