using System.Diagnostics;
using System.Numerics;
using static Verdict;

const string via = "Provider.Read(x)";
var fixtures = new Fixtures();
using var direct = fixtures.Make("8");
using var indirect = fixtures.Make(via);
using var hidden = fixtures.Make("State.Rate");
using var nested = fixtures.Make(via, "State.Rate");
using var rebound = fixtures.Make("Provider.Other(x)");
using var initialized = fixtures.Make(via, initializer: "static Provider() { State.Calls++; }");
using var division = fixtures.Make(via, "120 / x");
using var missing = fixtures.Make(via, missing: true);
using var changed = fixtures.Make(via, "11");
using var unrelated = fixtures.Make(via, peer: 2);
using var unsupported = fixtures.Make(via, "x + 8");
using var identical = fixtures.Make(via);

var cases = new (string Name, Snapshot Before, Snapshot After, Verdict Expected, string Witness, int Changes)[]
{
    ("unchanged", indirect, identical, Total, "8/8/0", 0),
    ("direct", direct, hidden, External, "8/11/0", 1),
    ("indirect", indirect, nested, External, "8/11/0", 1),
    ("retarget", indirect, rebound, External, "8/11/0", 1),
    ("initializer", indirect, initialized, Unknown, "8/8/1", 1),
    ("division", indirect, division, Division, "throw/throw/0", 1),
    ("missing", indirect, missing, Unknown, "missing", 1),
    ("constant", indirect, changed, Total, "11/11/0", 1),
    ("peer", indirect, unrelated, Total, "8/8/0", 2),
    ("unsupported", indirect, unsupported, Unknown, "8/8/0", 1)
};

void Require(bool condition, string message)
{
    if (!condition) throw new Exception(message);
}

Require(direct.Witness() == "8/8/0" && indirect.Witness() == "8/8/0", "baseline");
Require(indirect.Roots[1].CreateDelegate<Func<int, int>>()(0) == 1 &&
        unrelated.Roots[1].CreateDelegate<Func<int, int>>()(0) == 2, "peer replacement");
Require(unsupported.Roots[0].CreateDelegate<Func<int, int>>()(int.MaxValue) == int.MinValue + 7,
    "unchecked addition");
Require(indirect.Roots[0].GetMethodBody()!.GetILAsByteArray()!.SequenceEqual(
    rebound.Roots[0].GetMethodBody()!.GetILAsByteArray()!), "expected unchanged call token");
Require(new[] { nested, initialized, division, changed }.All(s => s.Pricing.SequenceEqual(indirect.Pricing)),
    "front assembly unexpectedly changed");
var full = new List<Verdict[]>();
foreach (var c in cases)
{
    // Only compare entries with identical assembly, type, name, signature and ordering.
    static string Id(System.Reflection.MethodInfo m) => $"{m.DeclaringType!.AssemblyQualifiedName} {m}";
    Require(c.Before.Roots.Select(Id).SequenceEqual(c.After.Roots.Select(Id)), c.Name);
    var verdicts = c.After.Roots.Select(m => Check.Analyze(c.After, m)).ToArray();
    var witness = c.After.Witness();
    Console.WriteLine($"{c.Name,-12} {verdicts[0],-10} {witness}");
    Require(verdicts[0] == c.Expected && verdicts.Skip(1).All(v => v == Total) && witness == c.Witness, c.Name);
    full.Add(verdicts);
}

foreach (var mode in Enum.GetValues<Mode>())
{
    var caches = cases.Select(c => new Cache(mode, c.Before)).ToArray();
    int invalid = 0, stale = 0, refused = 0, inspected = 0;
    for (int i = 0; i < cases.Length; i++)
    {
        var c = cases[i];
        var (verdicts, mask) = caches[i].Evaluate(c.After);
        inspected += BitOperations.PopCount((uint)mask);
        stale += BitOperations.PopCount((uint)(c.Changes & ~mask));
        invalid += verdicts.Zip(full[i]).Count(p => p.First == Total && p.Second != Total);
        // Only the unsupported addition is known independently to be total but refused.
        if (c.Name == "unsupported" && verdicts[0] != Total) refused++;
        if (mode != Mode.Signature) Require(verdicts.SequenceEqual(full[i]), c.Name);
        if (mode == Mode.Method) Require(mask == c.Changes, c.Name);
    }
    if (mode == Mode.Signature) Require(invalid == 7 && stale == 9, "unsafe control");
    else Require(invalid == 0 && stale == 0 && refused == 1, mode.ToString());

    Require(inspected == (mode switch
    {
        Mode.Full => 160, Mode.Signature => 0, Mode.Assembly => 144, Mode.Method => 9,
        _ => throw new Exception()
    }), "unexpected rechecks");

    // Exclude compilation, image load, baseline and witness execution. Include key recomputation.
    double Batch()
    {
        const int runs = 100;
        var start = Stopwatch.GetTimestamp();
        for (int n = 0; n < runs; n++)
            for (int i = 0; i < cases.Length; i++)
                caches[i].Evaluate(cases[i].After);
        return Stopwatch.GetElapsedTime(start).TotalMicroseconds / (runs * cases.Length);
    }
    Batch();
    var samples = Enumerable.Range(0, 9).Select(_ => Batch()).Order().ToArray();
    Console.WriteLine($"{mode,-10} rechecked={inspected} stale={stale} invalid={invalid} refused={refused} " +
                      $"bytes={caches[0].Bytes} median_us={samples[4]:F2}");
}
