// Enumerate cell allocations directly, independently of the transport solver.
internal static class Oracle
{
    public static void Run(Func<int[], int[], int[,], int[,]> solve)
    {
        int feasible = 0, impossible = 0, plusOne = 0;
        void Check(int[] left, int[] right, int[,] cost, int? optimum)
        {
            int[,] cells;
            try { cells = solve((int[])left.Clone(), (int[])right.Clone(), (int[,])cost.Clone()); }
            catch (InvalidDataException) when (optimum is null) { impossible++; return; }
            if (optimum is null) throw new InvalidOperationException("Inconsistent margins accepted");
            if (cells.GetLength(0) != left.Length || cells.GetLength(1) != right.Length)
                throw new InvalidOperationException("Unexpected allocation shape");

            long total = 0;
            var columns = new long[right.Length];
            for (int i = 0; i < left.Length; i++)
            {
                long row = 0;
                for (int j = 0; j < right.Length; j++)
                {
                    int amount = cells[i, j];
                    if (amount < 0 || (amount > 0 && cost[i, j] < 0))
                        throw new InvalidOperationException($"Invalid allocation at ({i},{j})");
                    row += amount;
                    columns[j] += amount;
                    total += (long)amount * cost[i, j];
                }
                if (row != left[i]) throw new InvalidOperationException($"Row {i} disagrees");
            }
            for (int j = 0; j < right.Length; j++)
                if (columns[j] != right[j]) throw new InvalidOperationException($"Column {j} disagrees");
            if (total != optimum) throw new InvalidOperationException($"Expected cost {optimum}, got {total}");
            if (left.Sum() <= 3)
            {
                int target = optimum.Value + 1;
                bool exists = Minimum(cost, left[0], right[0], right[1], right.ElementAtOrDefault(2), target) == target;
                if (Flow.CanAddOne(cells, cost) != exists)
                    throw new InvalidOperationException($"Expected cost {target} attainable: {exists}");
                if (exists) plusOne++;
            }
            feasible++;
        }

        var costs = new int[2, 3];
        for (int pattern = 0; pattern < 729; pattern++) // 3^6 matrices
        {
            int value = pattern;
            for (int i = 0; i < 6; i++, value /= 3) costs[i / 3, i % 3] = value % 3 - 1;
            for (int n = 0; n <= 3; n++)
            for (int first = 0; first <= n; first++)
            for (int a = 0; a <= n; a++)
            for (int b = 0; b <= n - a; b++)
            {
                int c = n - a - b;
                Check([first, n - first], [a, b, c], costs, Minimum(costs, first, a, b, c));
            }
        }
        if (feasible != 25_769 || impossible != 21_616)
            throw new InvalidOperationException("Incomplete 2×3 enumeration");
        Console.WriteLine($"2×3 oracle: {feasible + impossible} cases ({feasible} feasible, {impossible} impossible, {plusOne} attain min+1).");

        // The only zero-cost cell must be vacated to satisfy the second row.
        int[,] reverse = { { 0, 1 }, { 1, -1 } };
        Check([1, 1], [1, 1], reverse, 2);
        Check([1, 1], [1, 0], reverse, null);
        Check([1, 1], [1, 1], new int[,] { { 0, 1 }, { 0, 0 } }, 0); // 0 or 1
        Check([1, 1], [1, 1], new int[,] { { 0, 1 }, { 1, 0 } }, 0); // 0 or 2
        const int billion = 1_000_000_000;
        Check([billion, billion], [billion, billion], reverse, 2 * billion);
        Console.WriteLine("Also passed reverse-edge reassignment, mismatched totals and 2 billion units.");
    }

    // The first two cells determine the other four once both margins are fixed.
    private static int? Minimum(int[,] cost, int first, int a, int b, int c, int lowerBound = 0)
    {
        int? best = null;
        for (int x = 0; x <= a; x++)
        for (int y = 0; y <= b; y++)
        {
            int z = first - x - y;
            if (z < 0 || z > c) continue;
            ReadOnlySpan<int> cells = [x, y, z, a - x, b - y, c - z];
            int sum = 0;
            for (int i = 0; i < cells.Length; i++)
            {
                if (cells[i] == 0) continue; // A 2×2 table has an implicit empty third column.
                int unit = cost[i / 3, i % 3];
                if (unit < 0) { sum = -1; break; }
                sum += unit * cells[i];
            }
            if (sum >= lowerBound && (best is null || sum < best.Value)) best = sum;
        }
        return best;
    }
}
