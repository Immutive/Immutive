using System.Runtime.CompilerServices;
using Immutive.SemanticCollections;
using Immutive.Collections;

static class Program
{
    static int rejected, verified;
    static void Main()
    {
        Exhaustive();
        Ownership();
        Corrections();
#if MISUSE
        var edited = SteppedSequence.Create(0, 1, 3).WithValue(1, 1.25);
        SteppedSequence original = edited;
        _ = edited.Step;
#endif
        Rounding();
        Boundaries();
        Console.WriteLine($"PASS .NET {Environment.Version}: {verified} snapshots checked, {rejected} invalid operations rejected");
    }

    static void Check(bool ok, [CallerArgumentExpression(nameof(ok))] string expression = "")
    {
        if (!ok) throw new Exception(expression);
    }

    static void Reject(Action invalid, [CallerArgumentExpression(nameof(invalid))] string expression = "")
    {
        try { invalid(); }
        catch (ArgumentException) { rejected++; return; }
        throw new Exception($"Unexpected success: {expression}");
    }

    // The reference uses linear counts and fixed binary64 values. No inverse,
    // binary search, tolerance or regeneration from the implementation under test.
    static void Inspect(SortedSequence sequence, bool down, double[] expected)
    {
        Check(sequence.Count == expected.Length && sequence.Descending == down);
        ISortedSequence<double> contract = sequence;
        Check(contract.Select(BitConverter.DoubleToInt64Bits)
            .SequenceEqual(expected.Select(BitConverter.DoubleToInt64Bits)));
        Check(((System.Collections.IEnumerable)contract).Cast<double>().SequenceEqual(expected));
        var copy = sequence.ToArray();
        Check(copy.Length == expected.Length);
        for (int i = 0; i < expected.Length; i++)
        {
            long bits = BitConverter.DoubleToInt64Bits(expected[i]);
            Check(BitConverter.DoubleToInt64Bits(sequence[i]) == bits);
            Check(BitConverter.DoubleToInt64Bits(copy[i]) == bits);
        }
        var probes = expected.SelectMany(x => new[] { Math.BitDecrement(x), x, Math.BitIncrement(x) })
            .Concat([-double.MaxValue, -1, 0, 1, double.MaxValue]).Where(double.IsFinite).Distinct().ToArray();
        foreach (double low in probes)
        {
            int before = expected.Count(v => down ? v > low : v < low);
            Check(contract.LowerBound(low) == before);
            Check(contract.UpperBound(low) == before + expected.Count(x => x == low));
            foreach (double x in expected)
                Check(Math.Sign(contract.OrderingComparer.Compare(x, low)) ==
                    (down ? low.CompareTo(x) : x.CompareTo(low)));
            foreach (double high in probes)
            {
                if (high < low) continue;
                int start = down ? expected.Count(v => v > high) : before;
                int count = expected.Count(v => low <= v && v <= high);
                Check(sequence.Range(low, high) == (start, count));
            }
        }
        verified++;
    }

    static bool Valid(double[] input, bool down, bool duplicates) =>
        input.SequenceEqual(down ? input.OrderDescending() : input.Order()) &&
        (duplicates || input.Distinct().Count() == input.Length);

    // All sequences over {-1,0,1} of length 0..4, both directions and both
    // duplicate policies, followed by all one-position edits in a larger alphabet.
    static void Exhaustive()
    {
        int accepted = 0;
        foreach (bool down in new[] { false, true })
        foreach (bool duplicates in new[] { false, true })
        for (int n = 0, size = 1; n <= 4; n++, size *= 3)
        for (int code = 0; code < size; code++)
        {
            var input = new double[n];
            for (int i = 0, digits = code; i < n; i++, digits /= 3) input[i] = digits % 3 - 1;
            if (!Valid(input, down, duplicates))
            {
                Reject(() => StoredSequence.Copy(input, down, duplicates));
                continue;
            }
            var original = StoredSequence.Copy(input, down, duplicates);
            Check(original.AllowDuplicates == duplicates);
            accepted++;
            Inspect(original, down, input);
            for (int i = 0; i < n; i++)
            foreach (double value in new[] { -1d, -0.5, 0, 0.5, 1 })
            {
                var changed = (double[])input.Clone();
                changed[i] = value;
                if (Valid(changed, down, duplicates))
                    Inspect(original.WithValue(i, value), down, changed);
                else Reject(() => original.WithValue(i, value));
            }
            Inspect(original, down, input);
        }
        Check(accepted == 86);
    }

    static void Ownership()
    {
        double[] raw = [5, 3, 3, +0d, -0d, -2];
        var source = StoredSequence.Copy(raw, descending: true, allowDuplicates: true);
        raw[1] = double.NaN;
        StoredSequence slice = source.Slice(1, 4);
        Check(slice.AllowDuplicates && slice.WithValue(0, 4).AllowDuplicates);
        var export = slice.ToArray();
        export[0] = 100;
        Inspect(source, true, [5, 3, 3, +0d, -0d, -2]);
        Inspect(slice, true, [3, 3, +0d, -0d]);
        Check(slice.Range(-0d, +0d) == (2, 2));
        Inspect(slice.WithValue(1, -0d), true, [3, -0d, +0d, -0d]);
        Inspect(slice.WithValue(2, -0d), true, [3, 3, -0d, -0d]);
        Reject(() => StoredSequence.Copy([-0d, +0d]));
        Reject(() => slice.WithValue(1, -1));
        Inspect(slice, true, [3, 3, +0d, -0d]);
    }

    static void Corrections()
    {
        var generated = SteppedSequence.Create(0, 1, 3);
        var observed = StoredSequence.Copy([0, 1.125, 2]);
        StoredSequence corrected = generated.WithValue(1, 1.125);
        Check(!corrected.AllowDuplicates);
        Check(generated.LowerBound(1.0625) == 2 && corrected.LowerBound(1.0625) == 1);
        Check(generated.Range(1, 1).Count == 1 && observed.Range(1, 1).Count == 0);
        Inspect(corrected, false, [0, 1.125, 2]);
        Inspect(observed, false, [0, 1.125, 2]);
        Reject(() => generated.WithValue(1, 2));
        Reject(() => corrected.WithValue(1, -1));
        Reject(() => corrected.Slice(0, 2).WithValue(0, 1.125));
        Inspect(corrected.WithValue(1, 1), false, [0, 1, 2]);
        Inspect(corrected, false, [0, 1.125, 2]);
        Inspect(generated, false, [0, 1, 2]);
        var down = SteppedSequence.Create(3, -1, 4).Slice(1, 3);
        Inspect(down.WithValue(1, 0.75), true, [2, 0.75, 0]);
        Reject(() => down.WithValue(1, 2));
        Inspect(down, true, [2, 1, 0]);
    }

    static void Grid(double start, double step, double[] expected)
    {
        var sequence = SteppedSequence.Create(start, step, expected.Length);
        Check(sequence.Step == step);
        Inspect(sequence, step < 0, expected);
        for (int i = 0; i <= sequence.Count; i++)
        {
            SteppedSequence tail = sequence.Slice(i, sequence.Count - i);
            Check(tail.Step == step);
            Inspect(tail, step < 0, expected[i..]);
        }
    }

    static void Rounding()
    {
        const double big = 9007199254740992d, max = double.MaxValue, tiny = double.Epsilon;
        Grid(2, -1, []);
        Grid(-0d, 1, [+0d]); // positive zero product plus negative zero
        Grid(-0d, -1, [-0d]);
        Grid(0, tiny, [0, tiny, 2 * tiny]);
        Grid(-max, max, [-max, 0, max]);
        Grid(max, -max, [max, 0, -max]);
        Grid(big, 2, [big, big + 2, big + 4]);
        Reject(() => SteppedSequence.Create(big, 1.5, 5)); // internal collision
        Reject(() => SteppedSequence.Create(-big, -1.5, 5));
        Reject(() => SteppedSequence.Create(max, max, 2));
        Grid(1, 0.1, [1, 1.1, 1.2, 1.3]);
        Grid(0, 0.1, [0, 0.1, 0.2, 0.30000000000000004, 0.4, 0.5, 0.6000000000000001]);
        // One rounding of -1 + 3*(the binary64 approximation to 1/3) yields -2^-54.
        var third = SteppedSequence.Create(-1, 1d / 3, 4);
        Check(third[3] == -5.551115123125783e-17);
        var twice = SteppedSequence.Create(0, 0.1, 7).Slice(2, 5).Slice(3, 2);
        Inspect(twice, false, [0.5, 0.6000000000000001]);
        Check(twice.Range(0.6, 0.6) == (1, 0));
    }

    static void Boundaries()
    {
        Reject(() => SteppedSequence.Create(0, 1, -1));
        Reject(() => SteppedSequence.Create(0, -0d, 0));
        Reject(() => SteppedSequence.Create(0, 0, 1));
        foreach (SortedSequence sequence in new SortedSequence[]
                 { StoredSequence.Copy([]), StoredSequence.Copy([1]), SteppedSequence.Create(1, -1, 3) })
        {
            Reject(() => _ = sequence[-1]);
            Reject(() => _ = sequence[sequence.Count]);
            Reject(() => sequence.WithValue(sequence.Count, 0));
            Reject(() => sequence.Slice(-1, 0));
            Reject(() => sequence.Slice(0, -1));
            Reject(() => sequence.Slice(sequence.Count, int.MaxValue));
            Reject(() => sequence.Range(2, 1));
            Inspect(sequence.Slice(sequence.Count, 0), sequence.Descending, []);
            foreach (double bad in new[] { double.NaN, double.NegativeInfinity, double.PositiveInfinity })
            {
                Reject(() => SteppedSequence.Create(bad, 1, 0));
                Reject(() => SteppedSequence.Create(1, bad, 0));
                Reject(() => StoredSequence.Copy([bad], allowDuplicates: true));
                Reject(() => sequence.LowerBound(bad));
                Reject(() => sequence.UpperBound(bad));
                Reject(() => sequence.Range(bad, 1));
                Reject(() => sequence.Range(1, bad));
                if (sequence.Count > 0) Reject(() => sequence.WithValue(0, bad));
            }
        }
        var huge = SteppedSequence.Create(0, 1, int.MaxValue);
        Check(huge.LowerBound(int.MaxValue) == int.MaxValue);
        Check(huge.Range(0, int.MaxValue) == (0, int.MaxValue));
        Reject(() => huge.Slice(int.MaxValue, 1));
        Inspect(huge.Slice(int.MaxValue - 2, 2), false, [2147483645d, 2147483646d]);
    }
}
