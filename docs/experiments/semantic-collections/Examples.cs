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
        // Animation keyframes at 0.25 s intervals. The midpoint of 4 and 10 is 7.
        var seconds = UniformAxis.Create(0, 0.25, 5);
        double[] positions = [1, 4, 10, 2, 1];
        var motion = LinearSeries.Create(seconds, positions);
        positions[2] = 0;
        var window = seconds.Range(0.25, 0.75);
        double midpoint = motion.At(0.375);
        bool mismatch = Rejected(() => LinearSeries.Create(seconds, [1, 4, 10, 2]));
        Check(window == (1, 3) && midpoint == 7 && mismatch,
            $"Animation: window={window}, at 0.375 s={midpoint}, missing frame rejected={mismatch}");

        // Leaderboard in descending order. Keep both players with 501 points.
        double[] scores = [503, 501, 501, 500, 498];
        var ranking = SortedAxis.Copy(scores, descending: true);
        var group = ranking.Range(500, 501);
        var repeats = ranking.Range(501, 501);
        bool ambiguous = Rejected(() => StrictAxis.Copy(scores, descending: true));
        Check(group == (1, 3) && repeats == (1, 2) && ambiguous,
            $"Ranking: 500..501 points={group}, 501 points={repeats}, strict axis rejected={ambiguous}");

        // Replay keyframes. Moving 9 pixels in 9/8 s gives 8 pixels at 1 s.
        var recorded = StrictAxis.Copy([0, 1.125, 2]);
        var nominal = UniformAxis.Create(0, 1, 3);
        double[] offsets = [0, 9, 2];
        double actual = LinearSeries.Create(recorded, offsets).At(1);
        double rounded = LinearSeries.Create(nominal, offsets).At(1);
        Check(actual == 8 && rounded == 9 && recorded.Range(1, 1).Count == 0 && nominal.Range(1, 1).Count == 1,
            $"Replay: at 1 s recorded={actual}, rounded={rounded}, bias={rounded - actual}");

        // Credits per account. A debit can leave a negative balance.
        var row = NonNegative.Copy([0, 1, 2, 3]);
        var corrected = row.With(2, row[2] - 0.5);
        double residual = row[0] - 0.5;
        bool negative = Rejected(() => row.With(0, residual));
        Check(corrected[2] == 1.5 && row[2] == 2 && row[0] == 0 && negative,
            $"Credits: original={row[2]}, corrected={corrected[2]}, residual {residual} rejected={negative}");
    }
}
