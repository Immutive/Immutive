internal static class Examples
{
    private static void Check(bool expected, string result)
    {
        if (!expected) throw new InvalidOperationException(result);
        Console.WriteLine(result);
    }

    private static bool Rejected(Action attempt)
    {
        try { attempt(); }
        catch (ArgumentException) { return true; }
        return false;
    }

    internal static void Run()
    {
        // Chromatogram on an instrument-defined 0.25 s grid. The midpoint of 4 and 10 is 7.
        var seconds = UniformAxis.Create(0, 0.25, 5);
        double[] intensity = [1, 4, 10, 2, 1];
        var trace = LinearSeries.Create(seconds, intensity);
        intensity[2] = 0;
        var window = seconds.Range(0.25, 0.75);
        double midpoint = trace.At(0.375);
        bool mismatch = Rejected(() => LinearSeries.Create(seconds, [1, 4, 10, 2]));
        Check(window == (1, 3) && midpoint == 7 && mismatch,
            $"Chromatogram: window={window}, at 0.375 s={midpoint}, missing sample rejected={mismatch}");

        // Descending spectrum. Keep both observations at 501 nm until an aggregation rule is chosen.
        double[] nm = [503, 501, 501, 500, 498];
        var spectrum = SortedAxis.Copy(nm, descending: true);
        var band = spectrum.Range(500, 501);
        var repeats = spectrum.Range(501, 501);
        bool ambiguous = Rejected(() => StrictAxis.Copy(nm, descending: true));
        Check(band == (1, 3) && repeats == (1, 2) && ambiguous,
            $"Spectrum: 500..501 nm={band}, 501 nm={repeats}, strict axis rejected={ambiguous}");

        // Sensor timestamps. The measured ramp rises 9 units in 9/8 s, hence 8 units at 1 s.
        var measured = StrictAxis.Copy([0, 1.125, 2]);
        var nominal = UniformAxis.Create(0, 1, 3);
        double[] readings = [0, 9, 2];
        double actual = LinearSeries.Create(measured, readings).At(1);
        double rounded = LinearSeries.Create(nominal, readings).At(1);
        Check(actual == 8 && rounded == 9 && measured.Range(1, 1).Count == 0 && nominal.Range(1, 1).Count == 1,
            $"Sensor: at 1 s measured={actual}, rounded={rounded}, bias={rounded - actual}");

        // NMF row. Subtracting a baseline can violate nonnegativity even on valid input.
        var row = NonNegative.Copy([0, 1, 2, 3]);
        var corrected = row.With(2, row[2] - 0.5);
        double residual = row[0] - 0.5;
        bool negative = Rejected(() => row.With(0, residual));
        Check(corrected[2] == 1.5 && row[2] == 2 && row[0] == 0 && negative,
            $"NMF: original={row[2]}, corrected={corrected[2]}, residual {residual} rejected={negative}");
    }
}
