using System.Diagnostics;
using System.Globalization;
using T = Traces<Input, Observed>;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
if (args is not ([] or [_])) throw new ArgumentException("Optional argument: new output directory");
var timer = Stopwatch.StartNew();
var t = new T(4, () => new Session(Lane.Sync).Execute);
var planner = new Planner<Input, Observed>(t);
var plans = new Dictionary<string, string[]>
{
    ["access"] = T.Maximal(t.Access.SelectMany(layer => layer)),
    ["edge"] = T.Maximal(t.Transitions),
    ["uniform"] = planner.Uniform(),
    ["local"] = planner.Local(),
    ["all"] = T.Maximal(t.All)
};
var (code, index) = Export.Write(t, plans);
timer.Stop();
Console.WriteLine($"depth={t.Depth} enabled={t.All.Length} classes={string.Join(",", t.Access.Select(x => x.Length))}");
foreach (var (name, words) in plans)
{
    int missing = planner.Missing(words).Count();
    Console.WriteLine($"{name} cases={words.Length} steps={words.Sum(w => w.Length)} missing={missing}");
    if (missing != 0 && name is "uniform" or "local" or "all") throw new InvalidOperationException(name);
}
Proof.Check(t, plans["local"]);
if (!plans["all"].All(w => w.Length == 4)) throw new InvalidOperationException("unexpected terminal");
Tiny.Check();
Console.WriteLine($"selection including first use and rendering {timer.Elapsed.TotalMilliseconds:F2} ms");
if (args is [var output])
{
    if (Directory.Exists(output)) throw new IOException("Use a new output directory.");
    Directory.CreateDirectory(output);
    File.WriteAllText(Path.Combine(output, "Tests.g.cs"), code);
    File.WriteAllText(Path.Combine(output, "index.tsv"), index);
}
