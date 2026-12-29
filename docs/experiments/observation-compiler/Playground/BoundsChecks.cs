internal static class BoundsChecks
{
    public static void Run()
    {
        int inputs = 0, ranges = 0;
        for (int subset = 1; subset < 256; subset++)
        {
            int[] rows = Enumerable.Range(0, 8).Where(r => (subset & (1 << r)) != 0).ToArray();
            var expected = new Dictionary<(int N, int A, int B), (int Min, int Max)>();

            // Count every ordered input, including the empty one, before querying the plan.
            void Visit(int n, int a, int b, int target)
            {
                inputs++;
                var key = (n, a, b);
                expected[key] = expected.TryGetValue(key, out var seen)
                    ? (Math.Min(seen.Min, target), Math.Max(seen.Max, target))
                    : (target, target);
                if (n == 4) return;
                foreach (int r in rows)
                    Visit(n + 1, a + (r & 1), b + ((r >> 1) & 1), target + ((r >> 2) & 1));
            }
            Visit(0, 0, 0, 0);
            var plan = new Bounds(rows, 0, 1, 2);
            foreach (var ((n, a, b), want) in expected)
            {
                var got = plan.Range(n, a, b);
                if (got != want)
                    throw new InvalidOperationException($"Subset {subset}, ({n},{a},{b}): {got} != {want}");
                ranges++;
            }
        }

        // Sums of two valid counts may exceed Int32. Also exercise nonadjacent bit positions.
        const int size = int.MaxValue;
        const int x = 1 << 15, y = 1 << 7, z = 1 << 3;
        var both = new Bounds([0, x, y, x | y | z], 15, 7, 3);
        var one = new Bounds([0, 5, 6, 3], 0, 1, 2);
        if (both.Range(size, size, size) != (size, size) ||
            both.Range(size, size - 2, size - 1) != (size - 3, size - 2) ||
            both.Range(size, 0, size) != (0, 0) ||
            one.Range(size, size - 1, size - 2) != (1, 3) ||
            one.Range(size, size, 0) != (size, size))
            throw new InvalidOperationException("Incorrect bounds at Int32.MaxValue.");
        Console.WriteLine($"Bounds: 255 domains, {inputs} inputs, {ranges} feasible ranges, 5 Int32 boundary cases.");
    }
}
