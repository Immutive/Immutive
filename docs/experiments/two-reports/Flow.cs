// Integer transportation by successive shortest augmenting paths.
// One vertex per bucket, even when a bucket represents a million rows.
internal static class Flow
{
    public static int[,] Solve(int[] left, int[] right, int[,] costs)
    {
        int rows = left.Length, cols = right.Length;
        long total = left.Sum(x => (long)x);
        if (costs.GetLength(0) != rows || costs.GetLength(1) != cols ||
            left.Any(x => x < 0) || right.Any(x => x < 0) ||
            total > int.MaxValue || total != right.Sum(x => (long)x))
            throw new InvalidDataException("Incompatible histograms");

        int source = rows + cols, sink = source + 1, n = sink + 1;
        var residual = new int[n, n];
        var cost = new int[n, n];
        for (int i = 0; i < rows; i++) residual[source, i] = left[i];
        for (int j = 0; j < cols; j++) residual[rows + j, sink] = right[j];
        for (int i = 0; i < rows; i++)
        for (int j = 0; j < cols; j++)
        {
            int c = costs[i, j];
            if (c == -1) continue;
            if (c is not (0 or 1)) throw new InvalidDataException("Invalid unit cost");
            residual[i, rows + j] = Math.Min(left[i], right[j]);
            cost[i, rows + j] = c;
            cost[rows + j, i] = -c; // Reassigning a previous match refunds its cost.
        }

        var distance = new int[n];
        var parent = new int[n];
        int remaining = (int)total;
        while (remaining > 0)
        {
            // Bellman-Ford handles negative reverse edges. Prefer fewer hops on
            // equal cost: a simple path uses fewer than n edges.
            Array.Fill(distance, int.MaxValue);
            distance[source] = 0;
            for (int pass = 1; pass < n; pass++)
            {
                bool changed = false;
                for (int u = 0; u < n; u++)
                {
                    if (distance[u] == int.MaxValue) continue;
                    for (int v = 0; v < n; v++)
                    {
                        if (residual[u, v] == 0) continue;
                        int next = distance[u] + cost[u, v] * n + 1;
                        if (next >= distance[v]) continue;
                        distance[v] = next;
                        parent[v] = u;
                        changed = true;
                    }
                }
                if (!changed) break;
            }
            if (distance[sink] == int.MaxValue)
                throw new InvalidDataException("No joint distribution satisfies both histograms");

            int amount = remaining;
            for (int v = sink; v != source; v = parent[v])
                amount = Math.Min(amount, residual[parent[v], v]);
            for (int v = sink; v != source; v = parent[v])
            {
                residual[parent[v], v] -= amount;
                residual[v, parent[v]] += amount;
            }
            remaining -= amount;
        }

        // Each reverse capacity is exactly the net allocation on that pair.
        var result = new int[rows, cols];
        for (int i = 0; i < rows; i++)
        for (int j = 0; j < cols; j++)
            result[i, j] = residual[rows + j, i];
        return result;
    }

    // Starting at an optimum, can a margin-preserving change cost exactly one?
    // A different allocation is an integral circulation in the residual graph.
    // Its cycles have nonnegative integer cost, so one of them must cost one.
    // The optional parallel edge represents both possible outcomes in one cell.
    public static bool CanAddOne(int[,] allocation, int[,] costs, bool[,]? alternatives = null)
    {
        int m = allocation.GetLength(0), n = allocation.GetLength(1), size = m+n;
        var arcs = new List<(int From, int To, int Cost)>();
        for (int i = 0; i < m; i++)
        for (int j = 0; j < n; j++)
        {
            if (costs[i,j] < 0) continue;
            // No cell capacity besides the two margins.
            arcs.Add((i, m+j, costs[i,j]));
            if (alternatives?[i,j] == true) arcs.Add((i, m+j, 1));
            if (allocation[i,j] > 0) arcs.Add((m+j, i, -costs[i,j]));
        }

        // Shortest distances from a virtual source make all reduced costs
        // nonnegative. On cycles the differences in potentials cancel.
        int[] potential = new int[size];
        for (int pass = 1; pass < size; pass++)
            foreach (var (u,v,c) in arcs)
                potential[v] = Math.Min(potential[v], potential[u] + c);
        var free = new bool[size,size];
        foreach (var (u,v,c) in arcs)
        {
            int reduced = c + potential[u] - potential[v];
            if (reduced < 0) throw new InvalidDataException("Expected an optimal allocation");
            if (reduced == 0) free[u,v] = true;
        }
        for (int k = 0; k < size; k++)
        for (int i = 0; i < size; i++)
            if (free[i,k])
                for (int j = 0; j < size; j++) free[i,j] |= free[k,j];

        // Exactly one unit-cost edge, with a free path back.
        foreach (var (u,v,c) in arcs)
            if (c + potential[u] - potential[v] == 1 && free[v,u]) return true;
        return false;
    }
}
