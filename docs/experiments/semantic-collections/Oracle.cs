// Reference results use sorting, sets and linear scans, never the production search or validation.
internal static class Oracle
{
    private static int checks, rejections;

    private static void Check(bool ok, string label)
    {
        if (!ok) throw new InvalidOperationException(label);
        checks++;
    }

    private static void Reject(Action invalid, [System.Runtime.CompilerServices.CallerArgumentExpression("invalid")] string label = "")
    {
        try { invalid(); }
        catch (ArgumentException) { rejections++; return; }
        throw new InvalidOperationException("Accepted " + label);
    }

    private static void Inspect(double[] expected, bool down, int count, bool descending,
        Func<int, double> at, Func<double, int> lower, Func<double, double, (int Start, int Count)> range)
    {
        Check(count == expected.Length && descending == down, "Axis metadata");
        for (int i = 0; i < expected.Length; i++)
            Check(at(i) == expected[i], $"Index {i}: expected {expected[i]:R}, got {at(i):R}");
        var probes = expected.SelectMany(x => new[] { Math.BitDecrement(x), x, Math.BitIncrement(x) })
            .Concat([-double.MaxValue, -1, 0, 0.3, 1, double.MaxValue])
            .Where(double.IsFinite).Distinct().Order().ToArray();
        foreach (double lo in probes)
        {
            Check(lower(lo) == expected.Count(x => down ? x > lo : x < lo), $"LowerBound {lo:R}");
            foreach (double hi in probes.Where(x => x >= lo))
            {
                int start = expected.Count(x => down ? x > hi : x < lo);
                int length = expected.Count(x => x >= lo && x <= hi);
                Check(range(lo, hi) == (start, length), $"Range [{lo:R}, {hi:R}]");
            }
        }
    }

    // Every sequence over {-1,0,1} of length 0..4, in both directions.
    private static void Exhaustive()
    {
        foreach (bool down in new[] { false, true })
        for (int n = 0, size = 1; n <= 4; n++, size *= 3)
        for (int code = 0; code < size; code++)
        {
            double[] input = new double[n];
            for (int j = 0, k = code; j < n; j++, k /= 3) input[j] = k % 3 - 1;
            if (input.Contains(-1)) Reject(() => NonNegative.Copy(input));
            else
            {
                var nn = NonNegative.Copy(input);
                Check(nn.Count == n && input.SequenceEqual(Enumerable.Range(0, n).Select(i => nn[i])), "Nonnegative");
            }
            if (!input.SequenceEqual(down ? input.OrderDescending() : input.Order()))
            {
                Reject(() => SortedAxis.Copy(input, down));
                Reject(() => StrictAxis.Copy(input, down));
                continue;
            }
            var sorted = SortedAxis.Copy(input, down);
            Inspect(input, down, sorted.Count, sorted.Descending, i => sorted[i], sorted.LowerBound, sorted.Range);
            if (input.Distinct().Count() != n) Reject(() => StrictAxis.Copy(input, down));
            else
            {
                var strict = StrictAxis.Copy(input, down);
                Inspect(input, down, strict.Count, strict.Descending, i => strict[i], strict.LowerBound, strict.Range);
            }
        }
    }

    private static void Grid(double origin, double step, double[] expected)
    {
        var axis = UniformAxis.Create(origin, step, expected.Length);
        Inspect(expected, step < 0, axis.Count, axis.Descending, i => axis[i], axis.LowerBound, axis.Range);
        for (int k = 0; k <= axis.Count; k++)
        {
            UniformAxis slice = axis.Slice(k, axis.Count - k);
            Check(slice.Count == axis.Count - k && slice.Descending == axis.Descending, "Slice metadata");
            for (int j = 0; j < slice.Count; j++)
                Check(slice[j] == expected[k + j] && slice.LowerBound(expected[k + j]) == j, "Slice origin");
        }
    }

    internal static void Run()
    {
        checks = rejections = 0;
        Exhaustive();
        const double max = double.MaxValue, big = 9007199254740992d, tiny = double.Epsilon;
        Grid(0, 1, []);
        Grid(-1, -2, [-1]);
        Grid(-max, max, [-max, 0, max]);
        Grid(0, tiny, [0, tiny, 2 * tiny]);
        Grid(big, 2, [big, big + 2, big + 4]);
        // Binary64 knots rounded once from exact dyadic rationals. Rebasing at index 5 changes knot 6.
        Grid(0, 0.1, [0, 0.1, 0.2, 0.30000000000000004, 0.4, 0.5, 0.6000000000000001]);
        Grid(1, 0.1, [1, 1.1, 1.2, 1.3]); // (1.2 - 1) / 0.1 rounds below 2.
        Grid(1, -0.1, [1, 0.9, 0.8, 0.7, 0.6, 0.5, 0.39999999999999997, 0.29999999999999993,
            0.19999999999999996, 0.09999999999999995, -5.551115123125783e-17]);
        Reject(() => UniformAxis.Create(0, 1, -1));
        Reject(() => UniformAxis.Create(1, -0d, 2));
        Reject(() => UniformAxis.Create(max, max, 2));
        Reject(() => UniformAxis.Create(big, 1.5, 5)); // First and last intervals pass, middle pair collides.
        Reject(() => StrictAxis.Copy([-0d, +0d]));
        Reject(() => NonNegative.Copy([-tiny]));

        double[] source = [0, 2, 4];
        var sorted = SortedAxis.Copy(source);
        var strict = StrictAxis.Copy(source);
        var axis = UniformAxis.Create(0, 2, 3);
        var nn = NonNegative.Copy(source);
        Reject(() => _ = nn[-1]);
        Reject(() => nn.With(nn.Count, 0));
        var series = LinearSeries.Create(strict, source);
        source[1] = -1;
        Check(sorted[1] == 2 && strict[1] == 2 && nn[1] == 2 && series.At(2) == 2, "Input alias");
        foreach (Axis part in new Axis[] { sorted.Slice(1, 2), strict.Slice(1, 2), axis.Slice(1, 2) })
        {
            double[] exported = part.ToArray();
            Check(exported.SequenceEqual(new double[] { 2, 4 }), "Slice materialization");
            exported[0] = 50;
            Check(part[0] == 2, "Output alias");
        }
        StrictAxis edited = axis.With(1, 3);
        Check(edited[1] == 3 && axis[1] == 2 && edited.LowerBound(2) == 1, "Drop uniformity");
        Check(sorted.With(0, 2)[0] == 2 && strict.With(2, 3)[2] == 3, "Valid edits");
        Reject(() => sorted.With(0, 3));
        Reject(() => strict.With(1, 0));
        Reject(() => axis.With(2, 2));
        Check(sorted[0] == 0 && strict[1] == 2 && axis[2] == 4, "Failed edits preserve snapshots");
        SortedAxis cut = SortedAxis.Copy([5, 3, 3, 0], true).Slice(1, 2);
        StrictAxis tail = StrictAxis.Copy([5, 3, 0], true).Slice(1, 2);
        Check(cut.Descending && cut.Range(3, 3) == (0, 2), "Descending duplicate slice");
        Check(cut.Sum() == 6 && tail.Sum() == 3 && axis.Slice(1, 2).Sum() == 6, "Sum over slice");
        Check(tail.Descending && tail.With(1, 2)[1] == 2 && tail[1] == 0, "Descending slice edit");
        Reject(() => tail.With(1, 4));
        Reject(() => sorted.Range(2, 1));
        Reject(() => strict.Slice(2, int.MaxValue));
        Reject(() => axis.Slice(-1, 1));
        Reject(() => axis.With(3, 5));
        Reject(() => LinearSeries.Create(strict, [1, 2]));
        Reject(() => LinearSeries.Create(strict.Slice(0, 1), [1]));
        Reject(() => series.At(-tiny));
        Reject(() => series.At(Math.BitIncrement(4)));
        var reverse = LinearSeries.Create(StrictAxis.Copy([4, 2, 1], true), [3, 5, 1]);
        Check(reverse.At(4) == 3 && reverse.At(1) == 1 && reverse.At(1.5) == 3, "Descending interpolation");
        Check(LinearSeries.Create(axis, [2, 4, 2]).At(3) == 3, "Uniform interpolation");
        Check(LinearSeries.Create(StrictAxis.Copy([-max, max]), [0, 2]).At(0) == 1, "Extreme abscissae");
        Check(LinearSeries.Create(StrictAxis.Copy([-1, 1]), [-max, max]).At(0) == 0, "Extreme ordinates");
        const double far = 18014398509481984d; // 2^54. At -1 the exact value is 2 - 2^-54.
        Check(LinearSeries.Create(StrictAxis.Copy([-far, 0]), [far, 1]).At(-1) == 2, "Near right endpoint");
        Check(LinearSeries.Create(StrictAxis.Copy([0, -far], true), [1, far]).At(-1) == 2, "Reversed endpoint");
        Check(LinearSeries.Create(StrictAxis.Copy([0, 1e300]), [0, 1e300]).At(1e-40) == 1e-40, "Tiny weight");
        foreach (double bad in new[] { double.NaN, double.NegativeInfinity, double.PositiveInfinity })
        {
            Reject(() => SortedAxis.Copy([bad]));
            Reject(() => StrictAxis.Copy([bad]));
            Reject(() => NonNegative.Copy([bad]));
            Reject(() => UniformAxis.Create(bad, 1, 0));
            Reject(() => UniformAxis.Create(0, bad, 0));
            Reject(() => sorted.With(1, bad));
            Reject(() => strict.With(1, bad));
            Reject(() => axis.With(1, bad));
            Reject(() => sorted.LowerBound(bad));
            Reject(() => axis.Range(0, bad));
            Reject(() => LinearSeries.Create(strict, [1, bad, 3]));
            Reject(() => series.At(bad));
        }
        Console.WriteLine($"Oracle: {checks} checks, {rejections} required rejections");
    }
}
