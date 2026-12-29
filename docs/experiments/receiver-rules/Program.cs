using System.Diagnostics;
using System.Text;
using static Evidence;

if (args.Length == 0)
{
    foreach (var view in Enum.GetValues<View>())
    {
        Console.WriteLine(view);
        var rules = Rule.Infer(Cases.Print, view);
        if (rules.Length == 0) Console.WriteLine("  no solution");
        foreach (var rule in rules) Console.WriteLine("  " + string.Join("\n  ", rule.Conditions()));
    }
    return;
}
if (args is not ["--check", _]) throw new ArgumentException("Specify --check OUT_DIR or no arguments");
Tests();
Languages.Tests();
var verdicts = new StringBuilder("job,view,mask,valid\n");
var frontier = new StringBuilder("job,view,mask,live\n");
var costs = new StringBuilder("job,view,states,checked_by_search,all_tables,valid,median_us,median_allocated_bytes\n");
var rulesText = new StringBuilder();
var counterexamples = new StringBuilder();
var histories = new StringBuilder();
int replays = 0, comparisons = 0;
Run(Cases.Print);
Run(Cases.Import);
Run(Cases.Replace);
Run(Cases.ReplaceOnce);
Directory.CreateDirectory(args[1]);
Save("verdicts.csv", verdicts);
Save("frontier.csv", frontier);
Save("rules.txt", rulesText);
Save("failures.txt", counterexamples);
Save("histories.txt", histories);
Save("projections.txt", new StringBuilder(string.Join("\n", Projection.Test())));
Save("costs.csv", costs);
Console.WriteLine($"{replays} failing paths replayed, {comparisons} trace inclusion checks.");

void Save(string name, StringBuilder content) =>
    File.WriteAllText(Path.Combine(args[1], name), content.ToString().ReplaceLineEndings("\n").TrimEnd() + "\n");

void Run<T>(Goal<T> goal) where T : struct
{
    var best = new Dictionary<View, Dictionary<string,int>[]>();
    foreach (var view in Enum.GetValues<View>())
    {
        var g = Receiver.Build(goal, view);
        var result = Search.Infer(g);
        int count = 0, valid = 0;
        foreach (var table in Tables(g))
        {
            bool allowed = result.Covers(table);
            if (allowed) valid++;
            verdicts.AppendLine($"{g.Job},{view},{table},{(allowed ? 1 : 0)}");
            count++;
        }

        foreach (var bad in result.Conflicts)
        {
            Replay(g, bad, g.All);
            replays++;
        }

        string header = $"[{g.Job} / {view}]";
        counterexamples.AppendLine(header);
        rulesText.AppendLine(header);
        if (result.Frontier.Length == 0)
        {
            Require(valid == 0, "lost valid table");
            rulesText.AppendLine("  no solution");
            foreach (string explanation in Explain(g, result)) counterexamples.AppendLine(explanation);
        }

        foreach (var solution in result.Frontier)
        {
            frontier.AppendLine($"{g.Job},{g.View},{solution.Table},{solution.Live}");
            foreach (string line in new Rule(g, solution).Conditions()) rulesText.AppendLine("  " + line);
            var traces = Search.History(g, solution.Table);
            if (result.Frontier.Length == 1) best.Add(view, traces);
            foreach (int table in Tables(g).Where(result.Covers))
            {
                // Each of these test cases has a single greatest language.
                comparisons++;
                Require(Languages.Difference(Search.History(g, table), traces) == null, "incomparable policy");
            }
            // Re-enable each excluded action independently. All must fail.
            foreach (var row in g.Rows)
            {
                for (int bits = row.All & ~solution.Table; bits != 0; bits &= bits - 1)
                {
                    int bit = bits & -bits, relaxed = solution.Table | bit;
                    var bad = Search.Check(g, relaxed, out _) ?? throw new InvalidOperationException("not maximal");
                    Require((bad.Cells & bit) != 0, "new cell missing");
                    counterexamples.AppendLine($"  allow {row.When} / {row.Actions(bit)} -> {Replay(g, bad, relaxed)}");
                    replays++;
                }
            }
        }
        rulesText.AppendLine();
        counterexamples.AppendLine();

        const int repetitions = 11;
        var times = new double[repetitions];
        var bytes = new long[repetitions];
        for (int i = 0; i < repetitions; i++)
        {
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            var again = Search.Infer(Receiver.Build(goal, view));
            times[i] = Stopwatch.GetElapsedTime(start).TotalMicroseconds;
            bytes[i] = GC.GetAllocatedBytesForCurrentThread() - allocated;
            Require(result.Frontier.SequenceEqual(again.Frontier), "unstable solution");
        }
        costs.AppendLine(FormattableString.Invariant(
            $"{g.Job},{view},{g.Nodes.Length},{result.Examined},{count},{valid},{times.Order().ElementAt(5):F1},{bytes.Order().ElementAt(5)}"));
    }

    foreach (var (a, left) in best)
    foreach (var (b, right) in best)
    {
        if (a == b || a == View.Volatile || b == View.Volatile) continue;
        // All other views have exactly the same environment and event alphabet.
        comparisons++;
        var trace = Languages.Difference(left, right);
        string relation = trace == null ? "included" : "left only via " + string.Join(" -> ", trace);
        histories.AppendLine($"{goal.Name} | {a} vs {b} | {relation}");
        if (trace != null)
        {
            Require(Allows(left, trace) && !Allows(right, trace), "invalid separating path");
        }
    }
}

static bool Allows(Dictionary<string,int>[] world, string[] trace)
{
    int state = 0;
    foreach (var label in trace)
        if (!world[state].TryGetValue(label, out state)) return false;
    return true;
}
