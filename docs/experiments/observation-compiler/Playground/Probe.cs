internal sealed partial class Plan<T>
{
    public readonly record struct Answer(int Count, int RowsRead, int NodesVisited, int ReadGroupMask);

    public Probe Prepare(Condition<T> target) => new(this, Id(target));

    internal sealed class Probe
    {
        private readonly Plan<T> owner;
        private readonly int target, full;
        private readonly List<(int Read, Formula Formula, int[] Inputs)> choices = [];
        public int Alternatives => choices.Count + 1; // plus reading all rows

        internal Probe(Plan<T> plan, int id)
        {
            (owner, target) = (plan, id);
            var index = plan.Positions;
            if (index is { TrackGroups: false }) throw new ArgumentException("Select trackGroups for indexed probes.");
            int classes = index?.Classes ?? 1;
            full = (1 << classes) - 1;
            // Precompute the residual formula for every nonempty set we might leave unread.
            // The proof is independent of the snapshot and of the real group sizes.
            for (int read = 0; read < full; read++)
            {
                var rows = plan.Schema.Signatures
                    .Where(m => (read & (1 << (index?.Group(m) ?? 0))) == 0).ToArray();
                int[] group = rows.Select(m => index?.Group(m) ?? 0).ToArray();
                var basis = new Basis(rows, [.. plan.keys, .. Enumerable.Range(16, classes)], group);
                if (basis.Derive(id) is not { } formula) continue;
                int[] inputs = basis.Keys.Select(k => k >= 16 ? k : Array.IndexOf(plan.keys, k)).ToArray();
                choices.Add((read, formula, inputs));
            }
        }

        internal Answer Read(Plan<T> plan, Source<T> source, int[] counts, Positions? index, int[]? groups, Action<int>? trace)
        {
            if (plan != owner) throw new ArgumentException("Wrong plan.");
            int best = source.Length, selected = full;
            Formula? remaining = null;
            int[] inputs = [];
            foreach (var choice in choices)
            {
                int cost = 0;
                for (int i = 0; i < (groups?.Length ?? 1); i++)
                    if ((choice.Read & (1 << i)) != 0) cost += groups?[i] ?? source.Length;
                if (cost >= best) continue;
                (best, selected, remaining, inputs) = (cost, choice.Read, choice.Formula, choice.Inputs);
                if (cost == 0) break;
            }
            int hits = 0, seen = 0, visits = 0;
            if (remaining == null)
            {
                int row = 0;
                source.Visit(item =>
                {
                    trace?.Invoke(row++);
                    hits += (plan.Schema.Classify(item) >> target) & 1;
                });
                return new(hits, source.Length, 0, full);
            }

            // Remove the selected rows' contributions. Now the precomputed formula applies
            // to the untouched remainder, even if the selected rows were all nonmatches.
            int[] rest = best == 0 ? counts : (int[])counts.Clone();
            if (best > 0)
                index!.VisitUntil(selected, 0, i =>
                {
                    trace?.Invoke(i);
                    int m = plan.Schema.Classify(source[i]);
                    seen++;
                    hits += (m >> target) & 1;
                    for (int j = 0; j < rest.Length; j++) rest[j] -= (m >> plan.keys[j]) & 1;
                    return false;
                }, ref visits);
            if (seen != best) throw new InvalidOperationException("Projection and version disagree.");
            Span<int> args = stackalloc int[inputs.Length];
            for (int j = 0; j < args.Length; j++)
                args[j] = inputs[j] < 16 ? rest[inputs[j]] : groups![inputs[j] - 16];
            return new(hits + remaining.Evaluate(source.Length - seen, args), seen, visits, selected);
        }
    }
}
