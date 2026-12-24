using System.Runtime.CompilerServices;

internal static class Oracle
{
    public static void Run()
    {
        const int min = int.MinValue, max = int.MaxValue;
        int checks = 0, rejected = 0;
        void Check(bool ok, [CallerArgumentExpression(nameof(ok))] string label = "")
        {
            if (!ok) throw new InvalidOperationException(label);
            checks++;
        }
        void Reject(Action action, bool overflow = false, [CallerArgumentExpression(nameof(action))] string label = "")
        {
            try { action(); }
            catch (ArgumentException e) when (!overflow || e is ArgumentOutOfRangeException) { rejected++; return; }
            throw new InvalidOperationException("Accepted " + label);
        }

        // A linear count of elements on each side works for duplicates and either direction.
        void Inspect(ValueSortedSequence<int> actual, int[] expected, bool down)
        {
            Check(actual.Count == expected.Length && actual.SequenceEqual(expected));
            for (int i = 0; i < expected.Length; i++) Check(actual[i] == expected[i]);
            foreach (int q in expected.Concat([min, min + 1, -2, -1, 0, 1, 2, max - 1, max]).Distinct())
            {
                Check(actual.LowerBound(q) == expected.Count(v => down ? v > q : v < q));
                Check(actual.Contains(q) == expected.Contains(q));
                Check(actual.UpperBound(q) == expected.Count(v => down ? v >= q : v <= q));
            }
        }
        void Exercise(ValueSortedSequence<int> actual, int[] expected, bool down)
        {
            Inspect(actual, expected, down);
            for (int start = 0; start <= expected.Length; start++)
            for (int count = 0; count <= expected.Length - start; count++)
                Inspect(actual.Slice(start, count), expected.Skip(start).Take(count).ToArray(), down);
            for (int i = 0; i < expected.Length; i++)
            foreach (int value in new[] { min, -1, 0, 1, max })
            {
                int[] copy = (int[])expected.Clone();
                copy[i] = value;
                if (copy.SequenceEqual(down ? copy.OrderDescending() : copy.Order()))
                    Inspect(actual.SetItem(i, value), copy, down);
                else
                    Reject(() => actual.SetItem(i, value));
                Check(actual.SequenceEqual(expected));
            }
        }

        // Exhaust every word over {-1, 0, 1} up to length four. Never repair invalid input.
        var reverse = Comparer<int>.Create((a, b) => b.CompareTo(a));
        foreach (bool down in new[] { false, true })
        for (int n = 0, words = 1; n <= 4; n++, words *= 3)
        for (int code = 0; code < words; code++)
        {
            int[] input = new int[n];
            for (int i = 0, k = code; i < n; i++, k /= 3) input[i] = k % 3 - 1;
            ValueSortedSequence<int> Build() => ValueSortedSequence<int>.FromSorted(input, down ? reverse : null);
            int[] expected = (down ? input.OrderDescending() : input.Order()).ToArray();
            if (!expected.SequenceEqual(input)) { Reject(() => Build()); continue; }
            var sorted = Build();
            Array.Fill(input, max);
            Exercise(sorted, expected, down);
        }

        // Repeated addition in a wider type checks the progression independently of its index formula.
        foreach (int first in new[] { min, min + 1, -1, 0, 1, max - 1, max })
        foreach (int step in new[] { min, -3, -1, 1, 3, max })
        for (int n = 0; n <= 4; n++)
        {
            var values = new List<long>();
            long next = first;
            for (int i = 0; i < n; i++, next += step) values.Add(next);
            if (values.Any(x => x < min || x > max))
                Reject(() => ValueSortedSequence.Progression(first, step, n), overflow: true);
            else
                Exercise(ValueSortedSequence.Progression(first, step, n), values.Select(x => (int)x).ToArray(), step < 0);
        }
        Reject(() => ValueSortedSequence<int>.FromSorted(null!));
        Reject(() => ValueSortedSequence.Progression(0, 0, 0));
        Reject(() => ValueSortedSequence.Progression(0, 0, 1));
        Reject(() => ValueSortedSequence.Progression(0, 1, -1));
        Reject(() => ValueSortedSequence.Progression(max, max, max), overflow: true);
        foreach (var seq in new[] { ValueSortedSequence<int>.FromSorted([1, 2]), ValueSortedSequence.Progression(1, 1, 2) })
        {
            Reject(() => _ = seq[-1]);
            Reject(() => _ = seq[seq.Count]);
            Reject(() => seq.Slice(-1, 0));
            Reject(() => seq.Slice(1, -1));
            Reject(() => seq.Slice(1, max));
            Reject(() => seq.SetItem(2, 3));
        }

        // Neither enumerate nor materialize a full Int32-sized progression.
        var huge = ValueSortedSequence.Progression(min, 2, max);
        Check(huge.Count == max && huge[max - 1] == max - 3);
        Check(huge.LowerBound(max) == max && huge.UpperBound(max - 3) == max);
        Inspect(huge.Slice(max - 2, 2), [max - 5, max - 3], false);
        Inspect(huge.Slice(max, 0), [], false);
        var descending = ValueSortedSequence.Progression(max, -2, max);
        Check(descending.LowerBound(min) == max && descending.UpperBound(min + 3) == max);
        Inspect(descending.Slice(1, max - 1).Slice(max - 3, 2), [min + 5, min + 3], true);
        Console.WriteLine($"Oracle: {checks} checks, {rejected} required rejections");
    }
}
