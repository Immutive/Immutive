using System.Text.Json;

internal static partial class Program
{
    sealed record Defect(string name, string model, string old, string @new);

    static Test[] Manual(string name, Machine baseline) =>
        (name == "Ticket" ? new[] { "AB", "B" } : ["AAAB", "B"]).Select(w => Test.From(baseline, w)).ToArray();

    static Test[] All(Machine baseline, int depth) => Enumerable.Range(0, 1 << depth).Select(i =>
        Test.From(baseline, new string(Enumerable.Range(0, depth)
            .Select(d => (i & (1 << (depth-1-d))) == 0 ? 'A' : 'B').ToArray()))).ToArray();

    // Independent comparison on the original C# functions, no width assumption.
    // Breadth first traversal returns a shortest witness. Omit paths for timing.
    static string? Difference(Machine left, Machine right, bool paths = true)
    {
        var queue = new Queue<(int, int, string)>();
        var seen = new HashSet<(int, int)> { (0, 0) };
        queue.Enqueue((0, 0, ""));
        while (queue.TryDequeue(out var item))
        {
            var (x, y, word) = item;
            for (int j = 0; j < 2; j++)
            {
                var a = left.Step(x, j == 0);
                var b = right.Step(y, j == 0);
                if (a.Reply != b.Reply) return paths ? word + "AB"[j] : "";
                if (seen.Add((a.Next, b.Next)))
                    queue.Enqueue((a.Next, b.Next, paths ? word + "AB"[j] : ""));
            }
        }
        return null;
    }

    static void Evaluate(string output)
    {
        var defects = JsonSerializer.Deserialize<Defect[]>(File.ReadAllBytes("HeldOut.json"))!;
        var changes = new Dictionary<string, Bounds>();
        if (defects.Length != 6 || defects.Select(d => d.name).Distinct().Count() != 6)
            throw new InvalidDataException("Expected six independent changes");
        int tested = 0;
        foreach (string name in Names)
        {
            string source = File.ReadAllText($"Reference/{name}.cs");
            var original = Purity.Bind(source);
            var plan = new Verified(name, original);
            int width = plan.Reference.Width;
            var manual = Manual(name, original);
            var free = Test.Read(name, "free", original, 0);
            var all = All(original, 2*width-1);
            Console.WriteLine("change product/reachable/width manual free full direct verdict");
            void Compare(string label, string revision, string status)
            {
                var machine = Purity.Bind(revision);
                var b = Bounds.Derive(machine);
                changes.Add(label, b);
                var sample = Test.Mismatch(machine, manual);
                var small = Test.Mismatch(machine, free);
                var full = Test.Mismatch(machine, all);
                var witness = Difference(original, machine);
                string verdict = plan.Verify(revision);
                Console.WriteLine($"{label} {b.Product}/{b.Raw.Length}/{b.Width} {sample ?? "-"} " +
                    $"{small ?? "-"} {full ?? "-"} {witness ?? "-"} {verdict}");
                if (!verdict.StartsWith(status, StringComparison.Ordinal) ||
                    (status == "PASS") != (witness is null) ||
                    (b.Width <= width && ((small is null) != (witness is null) || (full is null) != (witness is null))))
                    throw new Exception("Disagreement for " + label);
                if (status == "OUTSIDE" && (small != null || (label == "FourthSave") != (full == null)))
                    throw new Exception("Expected a blind spot in the unguarded suite");
            }
            foreach (var bug in defects.Where(d => d.model == name))
            {
                if (source.Split(bug.old).Length != 2) throw new InvalidDataException("Stale mutation");
                Compare(bug.name, source.Replace(bug.old, bug.@new), "FAIL");
                tested++;
            }
            if (name != "Ticket") continue;
            // This pure change never leaves the original bit layout, yet suddenly
            // a previously irrelevant bit distinguishes two reachable histories.
            Compare("ThirdSave", source
                .Replace("!state.Audit, false", "!state.Audit, save && found")
                .Replace("save || found", "save ? !state.Reserved : found"), "OUTSIDE");

            string expanded = source.Replace("bool Reserved", "bool Reserved, bool Third")
                .Replace("!state.Audit, false", "!state.Audit, save && found, save && state.Reserved");
            Compare("ExtraUnusedHistory", expanded, "PASS");
            Compare("FourthSave", expanded.Replace("save || found", "save ? !state.Third : found"), "OUTSIDE");
            Compare("OneBit", source.Replace(", bool Audit, bool Reserved", "")
                .Replace(", !state.Audit, false", ""), "PASS");
            if (plan.Verify(source.Replace("save || found", "Provider.Read(save)")).StartsWith("UNKNOWN") &&
                plan.Verify(source.Replace("save || found", "System.Environment.TickCount == 1")).StartsWith("UNKNOWN"))
                Console.WriteLine("provider and hidden clock UNKNOWN");
            else throw new Exception("Unverified implementation");
        }
        if (tested != 6) throw new Exception("Skipped a change");
        using var file = File.Open(output, FileMode.CreateNew);
        JsonSerializer.Serialize(file, changes);
    }
}
