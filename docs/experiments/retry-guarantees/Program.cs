using System.Diagnostics;
using System.Text;
using static Checks;

bool verify = args is ["--check", _];
if (!verify && args.Length != 0) throw new ArgumentException("Specify --check OUT_DIR or no arguments");
if (verify)
{
    CutTests.Run();
    Limits();
    Hand(Cases.Print, s => s.Labels, 1);
    Hand(Cases.Import, s => s.Total, 7);
}

var table = new StringBuilder("job,policy,mask,safe,progress\n");
var summaries = new StringBuilder();
var paths = new StringBuilder();
var costs = new StringBuilder("job,policies,expanded,median_us,median_allocated_bytes\n");
Run(Cases.Print);
Run(Cases.Import);
Run(Cases.Replace);
Run(Cases.ReplaceOnce);
Console.Write(summaries);
if (verify)
{
    Directory.CreateDirectory(args[1]);
    Save("verdicts.csv", table);
    Save("summary.txt", summaries);
    Save("counterexamples.txt", paths);
    Save("costs.csv", costs);
}

void Save(string name, StringBuilder text) =>
    File.WriteAllText(Path.Combine(args[1], name), text.ToString().ReplaceLineEndings("\n").TrimEnd() + "\n");

static string Show(int mask) => $"{mask} [{(Promise)mask}]";
static string Describe(IEnumerable<int> masks) =>
    string.Join(" OR ", masks.Select(Show).DefaultIfEmpty("impossible"));

void Run<T>(Goal<T> goal) where T : struct
{
    Analysis[] Compute() => Policy.Candidates().Select(p => Derive.Explore(goal, p)).ToArray();
    var choices = Compute();
    var plans = Derive.Plans(choices);
    var minima = plans.Select(p => (int)p.Requires).ToArray();
    summaries.AppendLine($"{goal.Name}   {Describe(minima)}");
    foreach (var plan in plans)
        summaries.AppendLine($"  {(int)plan.Requires} with {plan.Controller.Name}");
    var noQuery = Derive.MinimalContracts(choices.Where(c => c.Policy.SendTimeout != Command.Query));
    var noRetry = Derive.MinimalContracts(choices.Where(c => c.Policy.SendTimeout != Command.Send &&
        c.Policy.QueryTimeout != Command.Send && c.Policy.Missing != Command.Send));
    summaries.AppendLine($"  without status queries   {Describe(noQuery)}");
    summaries.AppendLine($"  no further sends         {Describe(noRetry)}");
    if (!verify) return;

    Require(Derive.Plans(goal).SequenceEqual(plans), "typed result");
    Require(Derive.Plans(goal, p => p.SendTimeout != Command.Query)
        .Select(p => (int)p.Requires).SequenceEqual(noQuery), "filtered typed result");
    Require(noQuery.SequenceEqual([goal.Name == "Replace" ? 0 : 31]) && noRetry.Length == 0, "action constraints");
    Decisions(goal.Name, choices);
    paths.AppendLine($"[{goal.Name}]");
    if (goal.Name is "Print" or "Import")
    {
        // Find a pair of same-observation histories, without selecting fault names.
        var model = new Protocol<T>(goal, choices.Single(p => p.Policy.Name == "SSS").Policy);
        var alternatives = model.Steps(model.Start).Where(e => e.BlockedBy == Promise.None).ToList();
        var pair = (from x in alternatives from y in alternatives
                    where x.Observed == y.Observed && !goal.Complete(x.To.Value) && goal.Complete(y.To.Value)
                    select (x, y)).First();
        paths.AppendLine("Same observation, different completion");
        WriteStep(Step.From(pair.x));
        WriteStep(Step.From(pair.y));
    }

    foreach (var a in choices)
    {
        int accepted = 0;
        for (int mask = 0; mask < 128; mask++)
        {
            bool safe = a.Safe(mask), progress = a.Progress(mask);
            bool pass = safe && progress;
            Require(pass == a.Solutions.Any(min => (min & mask) == min), "incomplete hitting sets");
            if (pass) accepted++;
            table.AppendLine($"{goal.Name},{a.Policy.Name},{mask},{(safe ? 1 : 0)},{(progress ? 1 : 0)}");
            if (!safe) Replay(goal, a.Policy, mask, a.Counterexample(mask, false)!);
            if (!progress) Replay(goal, a.Policy, mask, a.Counterexample(mask, true)!);
        }
        if (a.Policy.Name is "Fresh" or "SSS" or "QQQ" or "HHH" or "QQS" or "QSS")
            summaries.AppendLine($"  {a.Policy.Name,-5} {accepted,3}/128   {Describe(a.Solutions)}");
    }

    foreach (int mask in minima)
    {
        var a = choices.First(c => c.Solutions.Contains(mask));
        foreach (var bit in Enum.GetValues<Promise>())
        {
            if ((mask & (int)bit) == 0) continue;
            int weaker = mask ^ (int)bit;
            Require(!choices.Any(c => c.Safe(weaker) && c.Progress(weaker)), "a smaller contract works");
            Trace(a, weaker, $"drop {bit} from {mask}");
        }
    }
    if (goal.Name == "Print")
    {
        Trace(choices.Single(a => a.Policy.Name == "Fresh"), 127, "blind retry");
        Trace(choices.Single(a => a.Policy.Name == "HHH"), 127, "hold");
        Trace(choices.Single(a => a.Policy.Name == "QQQ"), 127, "only query");
        Trace(choices.Single(a => a.Policy.Name == "QSS"), 111, "query timeout followed by send");
    }
    summaries.AppendLine();
    paths.AppendLine();

    void Trace(Analysis analysis, int mask, string title)
    {
        var example = analysis.Counterexample(mask) ?? throw new InvalidOperationException(title);
        paths.AppendLine($"{title} | {analysis.Policy.Name} | remaining {mask} | {example.Reason}");
        foreach (var step in example.Path) WriteStep(step);
    }

    const int repeats = 11;
    double[] us = new double[repeats];
    long[] allocated = new long[repeats];
    for (int i = 0; i < repeats; i++)
    {
        long bytes = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        var repeat = Derive.MinimalContracts(Compute());
        us[i] = Stopwatch.GetElapsedTime(start).TotalMicroseconds;
        allocated[i] = GC.GetAllocatedBytesForCurrentThread() - bytes;
        Require(repeat.SequenceEqual(minima), "unstable result");
    }
    costs.AppendLine(FormattableString.Invariant(
        $"{goal.Name},{choices.Length},{choices.Sum(p => p.Examined)},{us.Order().ElementAt(5):F1},{allocated.Order().ElementAt(5)}"));
}

void WriteStep(Step step)
{
    string runs = step.Runs == 2 ? "2+" : step.Runs.ToString();
    paths.AppendLine($"  {step.Event} | {step.Observed} | {step.Value} | runs={runs} record={step.Recorded} pending={step.Pending} next={step.Next}");
}
