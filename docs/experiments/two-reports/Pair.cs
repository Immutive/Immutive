using static Guard;

internal sealed record Sample(Invoice Row, int Multiplicity);
internal sealed record Endpoint(int Value, List<Sample> Groups, bool Adjacent);
internal enum Feasibility { Possible, Impossible, Unknown }
internal sealed record Answer(Plan Left, Plan Right, Endpoint Low, Endpoint High, int? Parity, List<Step> Steps)
{
    public Feasibility CanBe(int value, bool usePath = true)
    {
        if (value < Low.Value || value > High.Value) return Feasibility.Impossible;
        if (value == Low.Value || value == High.Value) return Feasibility.Possible;
        if (value == Low.Value+1) return Low.Adjacent ? Feasibility.Possible : Feasibility.Impossible;
        if (value == High.Value-1) return High.Adjacent ? Feasibility.Possible : Feasibility.Impossible;
        if (Parity is int p && (value & 1) != p) return Feasibility.Impossible;
        if (usePath && PathProof.Visits(Steps, value - Low.Value)) return Feasibility.Possible;
        return Feasibility.Unknown;
    }
}

internal static class Pair
{
    public static Answer Ask(Scope expected, int count, Record left, Rule publishedLeft,
        Record right, Rule publishedRight, Query<Invoice> target)
    {
        Require(left.Kind == Detail.Joint && right.Kind == Detail.Joint && target.Threshold == null);
        Require(publishedLeft.Signatures.Length <= 8 && publishedRight.Signatures.Length <= 8);
        // Reuse #384's single-report checks and bounds. Even two authentic
        // reports with matching metadata may turn out to be mutually inconsistent.
        var a = new Plan(left, new Expect(expected, count, publishedLeft), target);
        var b = new Plan(right, new Expect(expected, count, publishedRight), target);
        int m = publishedLeft.Signatures.Length, n = publishedRight.Signatures.Length;
        var examples = new Invoice?[m,n,2];
        foreach (var row in Representatives(publishedLeft, publishedRight, target.Rule))
        {
            int i = publishedLeft.Bin(Detail.Joint, publishedLeft.Code(row));
            int j = publishedRight.Bin(Detail.Joint, publishedRight.Code(row));
            int hit = target.Rule.Hit(target.Code(row));
            examples[i,j,hit] ??= row;
        }
        int[] rows = count == 0 ? new int[m] : left.Groups[0];
        int[] cols = count == 0 ? new int[n] : right.Groups[0];
        var delta = new int[m,n,2];
        var low = Extreme(0);
        var high = Extreme(1);
        var steps = PathProof.Decompose(delta);
        Require(steps.Sum(s => s.Change * s.Copies) == high.Value - low.Value);
        return new(a, b, low, high, Parity(rows, cols, examples), steps);

        Endpoint Extreme(int preferred)
        {
            // A unit costs one precisely when only the opposite answer exists.
            var costs = new int[m,n];
            var parallel = new bool[m,n];
            for (int i = 0; i < m; i++)
            for (int j = 0; j < n; j++)
            {
                parallel[i,j] = examples[i,j,0] != null && examples[i,j,1] != null;
                costs[i,j] = examples[i,j,preferred] != null ? 0 :
                    examples[i,j,1-preferred] != null ? 1 : -1;
            }
            var flow = Flow.Solve(rows, cols, costs);
            var groups = new List<Sample>();
            int hits = 0;
            for (int i = 0; i < m; i++)
            for (int j = 0; j < n; j++)
            {
                if (flow[i,j] == 0) continue;
                int result = preferred ^ costs[i,j];
                delta[i,j,result] += preferred == 1 ? flow[i,j] : -flow[i,j];
                hits += result * flow[i,j];
                groups.Add(new Sample(examples[i,j,result]!.Value, flow[i,j]));
            }
            return new(hits, groups, Flow.CanAddOne(flow, costs, parallel));
        }
    }

    // If hit(i,j) = color(i) XOR color(j) on every possible pair, the
    // parity of the answer is the sum of the colored margins modulo two.
    // A conflict means no certificate here, not that both parities occur.
    private static int? Parity(int[] rows, int[] cols, Invoice?[,,] examples)
    {
        int m = rows.Length, n = cols.Length;
        int[] margins = [..rows, ..cols];
        var colors = Enumerable.Repeat(-1, m+n).ToArray();
        int answer = 0;
        for (int root = 0; root < colors.Length; root++)
        {
            if (margins[root] == 0 || colors[root] >= 0) continue;
            var queue = new Queue<int>();
            colors[root] = 0;
            queue.Enqueue(root);
            while (queue.TryDequeue(out int u))
            {
                answer ^= margins[u] & colors[u];
                for (int v = u < m ? m : 0; v < (u < m ? m+n : m); v++)
                {
                    if (margins[v] == 0) continue;
                    int i = Math.Min(u,v), j = Math.Max(u,v)-m;
                    for (int hit = 0; hit <= 1; hit++)
                    {
                        if (examples[i,j,hit] == null) continue;
                        int wanted = colors[u] ^ hit;
                        if (colors[v] == wanted) continue;
                        if (colors[v] != -1) return null;
                        colors[v] = wanted;
                        queue.Enqueue(v);
                    }
                }
            }
        }
        return answer;
    }

    // This is the adapter for our example's three input fields. All numeric cuts
    // and all logical implications come from the generated rules.
    private static IEnumerable<Invoice> Representatives(params Rule[] rules)
    {
        var axes = rules.SelectMany(r => r.Axes).ToLookup(a => a.Name);
        Require(axes.All(a => a.Key is nameof(Invoice.Yen) or nameof(Invoice.Days) or nameof(Invoice.Flag)));
        int[] Starts(string name) => axes[name].SelectMany(a => a.Starts).Prepend(0)
            .Distinct().OrderBy(v => Math.Abs((long)v)).ToArray();
        int[] prices = Starts(nameof(Invoice.Yen)), days = Starts(nameof(Invoice.Days));
        Require((long)prices.Length * days.Length * 2 <= 65_536);
        foreach (int price in prices)
        foreach (int age in days)
        foreach (bool flag in new[] {false,true})
            yield return new(price, age, flag);
    }
}
