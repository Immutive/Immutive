using static Bits;
using System.Globalization;
using System.Text.Json;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
var code = Compiler.Read("Quote.cs");
var chart = Compiler.Read("Invoice.mmd");
// All edits fork the same original. Include a return, a cleared order total,
// signed arithmetic and equal decimal values represented at different scales.
var cases = (from units in new[] { 10, 11, 12, 9, 1, 0, -1 }
             from discount in new[] { 0m, 1000m, 2000m, 10000m, 11000m, 12000m, 0.00m }
             from rate in new[] { 10m, 0m, 8m, 12.5m, 10.00m }
             from limit in new[] { 11000m, 10999m, 11001m, 9500m, 12000m }
             select new Input(units, discount, rate, limit)).ToArray();

if (args is ["--compare", var path])
{
    try
    {
        var reference = Compiler.Compile("OriginalCode", code: code);
        var candidate = Compiler.Compile("CandidateDiagram", diagram: File.ReadAllText(path));
        var comparisons = cases.OrderBy(x => x.Edits)
            .Select(x => (x, CSharp: Run(x, reference), Diagram: Run(x, candidate))).ToArray();
        Console.WriteLine($"Compared {comparisons.Length} forks. Identical plan text: {reference.Generated == candidate.Generated}");
        Report("Screen (numeric)", (a, b) => a.Screen != b.Screen);
        Report("Screen (representation only)", (a, b) => a.Screen == b.Screen && !Same(a.Screen, b.Screen));
        Report("Desk", (a, b) => a.Desk != b.Desk);
        Report("Execution trace", (a, b) => a.Ran != b.Ran);
        void Report(string metric, Func<Observation, Observation, bool> differs)
        {
            var diffs = comparisons.Where(c => differs(c.CSharp, c.Diagram)).ToArray();
            Console.WriteLine($"{metric}: {diffs.Length} differences in this domain");
            if (diffs.Length == 0) return;
            var (x, a, b) = diffs[0];
            Console.WriteLine($"{x}\n  C#  {a}\n  DFD {b}");
        }
    }
    catch (Exception error) when (error is IOException or InvalidDataException or ArithmeticException)
    {
        Console.Error.WriteLine(error.Message);
        Environment.ExitCode = 1;
    }
    return;
}

var rerouted = chart.Replace("Net -->|net| Tax", "Subtotal -->|net| Tax");
var otherCode = code.Replace("net: net", "net: subtotal");
var net = Pair("AfterDiscount", code, chart);
var gross = Pair("BeforeDiscount", otherCode, rerouted);
Require(net.FromCode.Generated != gross.FromCode.Generated);
Console.WriteLine(net.FromCode.Chart);
Console.WriteLine("Changed one wire: Net -> Tax.net becomes Subtotal -> Tax.net");

static Observation Run(Input x, Plan p)
{
    var (amount, desk, ran, changed) = p.Edit(x.Units, x.Discount, x.Rate, x.Limit);
    return new(amount, desk, ran, changed);
}

static Observation Observe(Input x, (Plan FromCode, Plan FromDiagram) pair)
{
    var a = Run(x, pair.FromCode);
    var b = Run(x, pair.FromDiagram);
    Require(a == b && Same(a.Screen, b.Screen));
    return a;
}

var observations = cases.Select(x => new Trial(x, Observe(x, net), Observe(x, gross)))
    .OrderBy(x => x.Input.Edits).ToArray();
var initial = observations.Single(x => x.Input.Edits == 0);
Require(initial.After == initial.Before && initial.After is { Screen: 11000m, Desk: false, Ran: "" });
Console.WriteLine($"{cases.Length} forks x 2 wirings. C# / DFD generated identical source per wiring.");
Console.WriteLine($"After vs before discount: amount differs {observations.Count(x => x.After.Screen != x.Before.Screen)}, " +
    $"representation only {observations.Count(x => x.After.Screen == x.Before.Screen && !Same(x.After.Screen, x.Before.Screen))}, " +
    $"decision differs {observations.Count(x => x.After.Desk != x.Before.Desk)}, " +
    $"schedule differs {observations.Count(x => x.After.Ran != x.Before.Ran)}.");

var display = observations.First(x => x.After.Screen != x.Before.Screen);
var decision = observations.First(x => x.After.Desk != x.Before.Desk);
var representation = observations.First(x => x.After.Screen == x.Before.Screen &&
    !Same(x.After.Screen, x.Before.Screen));
var cost = observations.First(x => Same(x.After.Screen, x.Before.Screen) && x.After.Desk == x.Before.Desk &&
    x.After.Ran != x.Before.Ran);
Require(display.Input.Edits == 1 && decision.Input.Edits == 2);
foreach (var example in new[] { display, decision, representation, cost })
    Console.WriteLine($"{example.Input}\n  after  {example.After}\n  before {example.Before}");

Reject("wrong type", "FLOW001", () => Compiler.Compile("WrongType",
    diagram: chart.Replace("Discount[/Discount/]", "Lines")));
Reject("missing wire", "FLOW001", () => Compiler.Compile("Missing",
    diagram: chart.Replace("Rate[/Rate/] -->|percent| Tax", "")));
Reject("cycle", "FLOW001", () => Compiler.Compile("Cycle",
    diagram: chart.Replace("Net -->|net| Tax", "Total -->|net| Tax")));
Reject("hidden dependency", "FLOW001", () => Compiler.Compile("Clock", code: code,
    formulas: Compiler.Read("Invoice.cs").Replace("net + tax;", "net + tax + Environment.TickCount;")));
Reject("computed argument", "directly", () => Compiler.Compile("Computed",
    code: code.Replace("net: net", "net: net + 1m")));
Reject("mutating statement", "single local", () => Compiler.Compile("Mutable",
    code: code.Replace("var tax =", "net += 1m; var tax =")));
Reject("foreign call", "Foreign call", () => Compiler.Compile("Foreign",
    code: code.Replace("Total(net, tax)", "Math.Max(net, tax)")));
Reject("colliding names", "collapse", () => Compiler.Compile("Collision",
    code: code.Replace("var tax =", "var Net = Invoice.Net(subtotal, discount); var tax =")
              .Replace("= Net(subtotal", "= Invoice.Net(subtotal")));
// Independent tax would be ready before Net, changing the C# order of possibly throwing calls.
Reject("changed exception order", "reorder", () => Compiler.Compile("Reordered",
    code: code.Replace("net: net", "net: discount")));

if (args is ["--write", var output])
{
    Directory.CreateDirectory(output);
    File.WriteAllText(Path.Combine(output, "Invoice.mmd"), net.FromCode.Chart);
    File.WriteAllText(Path.Combine(output, "Rerouted.mmd"), gross.FromCode.Chart);
    File.WriteAllText(Path.Combine(output, "After.g.cs"), net.FromCode.Generated);
    File.WriteAllText(Path.Combine(output, "Before.g.cs"), gross.FromCode.Generated);
    File.WriteAllText(Path.Combine(output, "witnesses.json"), JsonSerializer.Serialize(new
        { initial, display, decision, representation, cost }, new JsonSerializerOptions { WriteIndented = true }));
}

static (Plan FromCode, Plan FromDiagram) Pair(string name, string code, string diagram)
{
    var a = Compiler.Compile(name + "Code", code: code);
    var b = Compiler.Compile(name + "Diagram", diagram: diagram);
    Require(a.Chart.TrimEnd() == diagram.TrimEnd() && a.Generated == b.Generated);
    return (a, b);
}

static void Require(bool ok)
{
    if (!ok) throw new Exception("Mismatched plans, traces or outputs.");
}

static void Reject(string name, string reason, Action attempt)
{
    try { attempt(); }
    catch (InvalidDataException ex) when (ex.Message.Contains(reason, StringComparison.Ordinal))
    {
        Console.WriteLine($"Rejected {name}: {ex.Message}");
        return;
    }
    throw new Exception("Accepted " + name);
}

internal sealed record Input(int Units, decimal Discount, decimal Rate, decimal Limit)
{
    public int Edits => (Units == 10 ? 0 : 1) + (Bits.Same(Discount, 0m) ? 0 : 1) +
        (Bits.Same(Rate, 10m) ? 0 : 1) + (Bits.Same(Limit, 11000m) ? 0 : 1);
}
internal sealed record Observation(decimal Screen, bool Desk, string Ran, string Changed);
internal sealed record Trial(Input Input, Observation After, Observation Before);
internal static class Bits
{
    public static bool Same(decimal x, decimal y) => decimal.GetBits(x).SequenceEqual(decimal.GetBits(y));
}
