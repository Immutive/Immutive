namespace Supported;

// Compose the real per-request graph with interleaved actions and one
// simultaneous host power failure. Each request owns a separate resource.
internal static class Products
{
    private readonly record struct Count(int States, int Edges);

    public static void Check(List<Edge> edges, string folder)
    {
        var nodes = edges.Select(e => e.From).Distinct().ToArray();
        if (nodes.Length != 8 || nodes[0] != new Node(Phase.Idle, 0))
            throw new InvalidOperationException("Expected eight keyed states");
        int Id(Node n) => Array.IndexOf(nodes, n);
        var reboot = nodes.Select(n => Id(edges.Single(e => e.From == n && e.Action == "PowerLoss").To)).ToArray();
        var local = nodes.Select(n => edges.Where(e => e.From == n && e.Action != "PowerLoss")
            .Select(e => (e.Action, To: Id(e.To))).ToArray()).ToArray();

        // Rank counts steps to Done after communication and storage recover.
        int Rank(int id)
        {
            int left = 0;
            while (nodes[id].Phase != Phase.Done)
            {
                if (++left > nodes.Length) throw new InvalidOperationException("Recovery cycle");
                id = local[id].Single(e => e.Action != "LostReply").To;
            }
            return left;
        }
        var rank = Enumerable.Range(0, nodes.Length).Select(Rank).ToArray();

        Count? Explore(int jobs, Admission policy, int budget, TextWriter? observed = null)
        {
            // 3 bits per slot encode the eight nodes, including hidden external facts.
            var pending = new Queue<int>();
            var seen = new HashSet<int> { 0 };
            int transitions = 0;
            pending.Enqueue(0);
            var phases = new Phase[jobs];
            int At(int value, int slot) => (value >> (slot * 3)) & 7;
            string Describe(int value) => string.Join('|', Enumerable.Range(0, jobs).Select(i =>
            {
                var node = nodes[At(value, i)];
                return $"{node.Phase}{node.Writes}";
            }));
            void Add(int source, int slot, string action, int next)
            {
                observed?.WriteLine($"{jobs},{policy},{Describe(source)},{slot},{action},{Describe(next)}");
                transitions++;
                if (seen.Add(next)) pending.Enqueue(next);
            }

            while (pending.TryDequeue(out int value))
            {
                int restarted = 0;
                bool unfinished = false, recoveryEnabled = false;
                for (int i = 0; i < jobs; i++)
                {
                    int id = At(value, i);
                    phases[i] = nodes[id].Phase;
                    unfinished |= phases[i] != Phase.Done;
                    restarted |= reboot[id] << (3 * i);
                }
                Add(value, -1, "PowerLoss", restarted);
                for (int i = 0; i < jobs; i++)
                {
                    int id = At(value, i);
                    foreach (var (action, to) in local[id])
                    {
                        if (action == "Accept" && !Protocol.CanStart(phases, i, policy)) continue;
                        if (action != "LostReply")
                        {
                            recoveryEnabled = true;
                            if (rank[to] >= rank[id]) throw new InvalidOperationException("Nondecreasing rank");
                        }
                        Add(value, i, action, value ^ ((id ^ to) << (3 * i)));
                    }
                }
                if (unfinished != recoveryEnabled) throw new InvalidOperationException("Deadlock");
                if (seen.Count > budget) return null;
            }
            return new(seen.Count, transitions);
        }

        using var output = File.CreateText(Path.Combine(folder, "counts.csv"));
        using var observed = File.CreateText(Path.Combine(folder, "admission.csv"));
        observed.WriteLine("jobs,policy,source,slot,action,target");
        output.WriteLine("jobs,policy,states,edges");
        for (int n = 1; n <= 5; n++)
        foreach (Admission policy in Enum.GetValues<Admission>())
        {
            var count = Explore(n, policy, 40_000, observed) ?? throw new InvalidOperationException("Inconclusive");
            output.WriteLine($"{n},{policy},{count.States},{count.Edges}");
        }
        if (Explore(5, Admission.Parallel, 1000) != null ||
            Explore(5, Admission.Serial, 1000) == null || Explore(5, Admission.Ordered, 1000) == null)
            throw new InvalidOperationException("Unexpected budget outcome");
    }
}
