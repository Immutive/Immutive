// A constructive *sufficient* test for interior counts. The difference between
// two integral joint tables with the same margins is a balanced, directed
// multigraph. Moving one cycle at a time leaves both reports unchanged.
internal sealed record Step(int Change, int Copies);
internal static class PathProof
{
    private sealed class Edge(int from, int to, int change, int count)
    {
        internal readonly int From = from, To = to, Change = change;
        internal int Remaining = count;
    }

    public static List<Step> Decompose(int[,,] delta)
    {
        int m = delta.GetLength(0), n = delta.GetLength(1);
        var edges = new List<Edge>();
        for (int i = 0; i < m; i++)
        for (int j = 0; j < n; j++)
        for (int hit = 0; hit <= 1; hit++)
        {
            int d = delta[i,j,hit];
            if (d > 0) edges.Add(new Edge(i,m+j,hit,d));
            if (d < 0) edges.Add(new Edge(m+j,i,-hit,-d));
        }
        var steps = new List<Step>();
        var next = new Edge?[m+n];
        while (edges.FirstOrDefault(e => e.Remaining > 0) is Edge seed)
        {
            Array.Clear(next);
            int vertex = seed.From;
            while (next[vertex] == null)
            {
                var edge = edges.First(e => e.From == vertex && e.Remaining > 0);
                next[vertex] = edge;
                vertex = edge.To;
            }
            int start = vertex, copies = int.MaxValue, change = 0;
            do
            {
                var edge = next[vertex]!;
                copies = Math.Min(copies,edge.Remaining);
                change += edge.Change;
                vertex = edge.To;
            } while (vertex != start);
            do
            {
                var edge = next[vertex]!;
                edge.Remaining -= copies;
                vertex = edge.To;
            } while (vertex != start);
            // Each cycle uses only deletions available in the low witness.
            // A negative step would contradict minimality.
            Guard.Require(change >= 0);
            if (change > 0) steps.Add(new Step(change,copies));
        }
        return steps;
    }

    public static bool Visits(List<Step> steps, int distance)
    {
        foreach (var step in steps)
        {
            int width = checked(step.Change * step.Copies);
            if (distance <= width) return distance % step.Change == 0;
            distance -= width;
        }
        return distance == 0;
    }
}
