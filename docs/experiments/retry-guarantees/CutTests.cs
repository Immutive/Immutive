internal static class CutTests
{
    public static void Run()
    {
        Expect(Cuts.Hit([]), [0]);
        Expect(Cuts.Hit([0]), []);
        Expect(Cuts.Hit([1, 6]), [3, 5]);
        Expect(Cuts.Hit([3, 5]), [1, 6]); // Minimal solutions can have different sizes.
        Expect(Cuts.Hit([1 << 30, 2]), [(1 << 30) | 2]);
        Reject(() => Cuts.Minimal([0, -1]));
        Reject(() => Cuts.Hit([0, int.MinValue]));

        // Every family of subsets of four bits, including the empty family.
        for (int family = 0; family < 1 << 16; family++)
        {
            var rows = new List<int>();
            for (int mask = 0; mask < 16; mask++)
                if ((family & (1 << mask)) != 0)
                    rows.Add(mask);
            CrossCheck(rows, 16);
        }

        var random = new Random(372);
        for (int i = 0; i < 512; i++)
        {
            var rows = new List<int>();
            int count = random.Next(1, 33);
            for (int j = 0; j < count; j++)
                rows.Add(random.Next(1, 128));
            rows.Add(rows[0]);
            CrossCheck(rows, 128);
        }
    }

    private static void CrossCheck(List<int> rows, int limit)
    {
        // Enumerate the whole powerset and inspect every proper subset independently.
        var hitting = new List<int>();
        for (int candidate = 0; candidate < limit; candidate++)
            if (rows.TrueForAll(row => (candidate & row) != 0))
                hitting.Add(candidate);

        static int[] Brute(List<int> masks) => masks.Distinct().Order()
            .Where(x => !masks.Exists(y => y != x && (x | y) == x)).ToArray();

        Expect(Cuts.Minimal(rows), Brute(rows));
        Expect(Cuts.Hit(rows), Brute(hitting));
    }

    private static void Expect(int[] actual, int[] expected)
    {
        if (!actual.SequenceEqual(expected))
            throw new InvalidOperationException(
                $"Expected [{string.Join(',', expected)}], got [{string.Join(',', actual)}].");
    }

    private static void Reject(Action action)
    {
        try { action(); }
        catch (ArgumentOutOfRangeException) { return; }
        throw new InvalidOperationException("Negative guarantee mask accepted.");
    }
}
