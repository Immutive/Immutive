// From program-semantics: dotnet run -c Release --project differential
using System.Diagnostics;
using System.Text.Json;
using Immutive.SemanticsAnalysis;

if (args is ["--replay"] && Console.IsOutputRedirected)
{
    JsonSerializer.Serialize(Console.OpenStandardOutput(), Fixture.Replay());
    return;
}
if (args.Length != 0) throw new ArgumentException("Run without arguments.");

var observations = RunChild().ToLookup(row => row.Method);
var (compilation, image, names) = Fixture.Compile();
var source = new AnalysisSession(compilation);
var il = new AnalysisSession(implementation: image);
int evaluations = 0, witnesses = 0;
List<string> accessDifferences = [];
foreach (var name in names)
{
    string key = "Generated." + name;
    var a = source.Analyze(key);
    var b = il.Analyze(key);
    Require(observations[name].Count() == 195, $"{key} missing runtime cases");
    foreach (var summary in new[] { a, b })
    {
        Require(summary.Complete, $"{key} {summary.Reason}");
        List<(int[] Inputs, Sample Result)> cases = [];
        foreach (var row in observations[name])
        {
            var sample = summary.Evaluate(row.Inputs, row.Cells);
            if (sample.Overflow != (row.Result == null) || sample.ReturnValue != row.Result
                || !row.After.SequenceEqual(sample.After))
                throw new InvalidOperationException(
                    $"{key} {(summary == a ? "source" : "IL")} expected {JsonSerializer.Serialize(row)}, " +
                    $"got {JsonSerializer.Serialize(sample)}");
            cases.Add((row.Inputs, sample));
            evaluations++;
        }
        foreach (var e in summary.Exits)
        {
            var w = e.Example;
            long Value(Term t) => (t.Parameter < 0 ? 0L : w.Inputs[t.Parameter]) + t.Offset;
            var sample = summary.Evaluate([.. w.Inputs], [.. w.Cells]);
            Require(sample.Overflow == e.Overflow &&
                sample.ReturnValue == (e.ReturnValue is { } t ? Value(t) : (long?)null) &&
                sample.After.Select(x => (long)x).SequenceEqual(e.After.Select(Value)), $"{key} exit witness");
            witnesses++;
        }
        CheckProperties(summary, cases);
    }
    var result = a.Compare(b, Observe.Return | Observe.Exception | Observe.ExternalState);
    Require(result.Verdict == Verdict.Proved, $"{key} source/IL mismatch {result}");
    // In Release, Roslyn can eliminate unused reads in K12 and K13.
    var accesses = a.Compare(b, Observe.Accesses);
    if (accesses.Verdict == Verdict.Refuted && name is "K12" or "K13")
    {
        var w = accesses.Counterexample!;
        var first = a.Evaluate([.. w.Inputs], [.. w.Cells]);
        var second = b.Evaluate([.. w.Inputs], [.. w.Cells]);
        Require(first.Reads.Length > second.Reads.Length, $"{key} missing dead-read witness");
        accessDifferences.Add(name);
    }
    else Require(accesses.Verdict == Verdict.Proved, $"{key} unexpected access difference {accesses}");
}
Console.WriteLine($"Seed 626, {names.Length} methods, {evaluations} sample checks, {witnesses} witness checks. " +
    $"Source/IL agree on return, exception and final state. Removed reads: {string.Join(", ", accessDifferences)}.");

void CheckProperties(Summary summary, List<(int[] Inputs, Sample Result)> cases)
{
    Precondition?[] conditions = [null, new(1, -3, 3), new(0, int.MaxValue, int.MaxValue), new(2, 2, -1)];
    foreach (var property in Enum.GetValues<Property>())
    foreach (var p in conditions)
    {
        var finding = summary.Verify(property, p, minimum: -2, maximum: 2, parameter: 0, offset: 1);
        string context = $"{summary.Method} {property} {p}";
        if (p != null && p.Minimum > p.Maximum)
        {
            Require(finding.Verdict == Verdict.Unknown, context + " empty precondition");
            continue;
        }
        bool Feasible(IReadOnlyList<int> x) =>
            p == null || p.Minimum <= x[p.Parameter] && x[p.Parameter] <= p.Maximum;
        bool Violates(Sample actual, int input) => property switch
        {
            Property.NoOverflow => actual.Overflow,
            Property.NoExternalRead => !actual.Reads.IsEmpty,
            Property.NoExternalWrite => !actual.Writes.IsEmpty,
            Property.ReturnsInRange => actual.Overflow || actual.ReturnValue is < -2 or > 2,
            Property.ReturnsInputPlus => actual.Overflow || actual.ReturnValue != 1L + input,
            _ => throw new ArgumentOutOfRangeException(nameof(property))
        };
        if (finding.Verdict == Verdict.Proved)
        {
            // A feasible sample can falsify a guarantee, never establish it.
            Require(!cases.Any(c => Feasible(c.Inputs) && Violates(c.Result, c.Inputs[0])),
                context + " sample contradicts proof");
            continue;
        }
        if (finding is not { Verdict: Verdict.Refuted, Counterexample: { } w })
            throw new InvalidOperationException(context + " missing witness");
        Require(Feasible(w.Inputs), context + " infeasible witness");
        Require(Violates(summary.Evaluate([.. w.Inputs], [.. w.Cells]), w.Inputs[0]),
            context + " witness fails to refute");
        witnesses++;
    }
}

static Observation[] RunChild()
{
    string host = Environment.ProcessPath ?? throw new InvalidOperationException("No process path");
    var info = new ProcessStartInfo(host) { UseShellExecute = false, RedirectStandardOutput = true };
    if (Path.GetFileNameWithoutExtension(host).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
        info.ArgumentList.Add(typeof(Fixture).Assembly.Location);
    info.ArgumentList.Add("--replay");
    using var process = Process.Start(info) ?? throw new InvalidOperationException("Replay failed to start");
    var rows = JsonSerializer.Deserialize<Observation[]>(process.StandardOutput.BaseStream);
    process.WaitForExit();
    Require(process.ExitCode == 0 && rows != null, "Replay failed");
    return rows!;
}

static void Require(bool condition, string context)
{
    if (!condition) throw new InvalidOperationException(context);
}
