using FactorySimulator;
using FactoryTrial;
using Plant = FactorySimulator.Factory;

var sample = Plant.Sample();
var full = new Automatic();
Console.WriteLine("FACTORY " + Automatic.Plan);
if (args.Contains("--expect-raw"))
{
    full.Calculate(sample);
    Equal(Plant.Calculate(sample), full.Calculate(sample));
    Check(Automatic.Plan == "raw" && full.Hits == 0, "missing reviewed sources must disable optimization");
    return;
}
Check(Automatic.Plan != "raw", "no recognized recipe for the current version");
var weak = new Automatic(Evidence.Immutable);
var none = new Automatic(Evidence.None);
var hand = new Manual();
var exact = new Automatic(Evidence.Exact);
var exactHand = new Manual(exact: true);
Func<Draft, Result>[] routes = [none.Calculate, weak.Calculate, full.Calculate, hand.Calculate, exact.Calculate, exactHand.Calculate];
Result Observe(Draft draft)
{
    var expected = Plant.Calculate(draft);
    foreach (var route in routes)
    {
        var actual = route(draft);
        Equal(expected, actual);
        // Even a caller that casts away IReadOnlyList must not corrupt the cache.
        ((StepResult[])actual.Steps)[0] = new(-1, -1m, false);
    }
    return expected;
}

Observe(sample);
var repriced = Observe(sample with { Price = 40m });
Check(repriced is { UnitCost: 0.1m, Output: 48000m, Energy: 120m }, "repricing");
Check(none.Hits == 0 && weak.Hits == 1 && weak.Revalidations == 1 &&
      full.Hits == 1 && full.Revalidations == 0, "evidence ablation");
Console.WriteLine($"PRICE 30->40 output={repriced.Output} energy={repriced.Energy} cost=0.075->{repriced.UnitCost} " +
                  "no-evidence=raw immutable=validate+reuse full=price-check+reuse");
var renamed = sample with { Products = [sample.Products[0] with { Name = "Lime" }] };
Observe(renamed);
Check(full.Hits == 2 && full.Revalidations == 1, "product-only change needs validation but not capacity");
var faster = sample with { Rates = sample.Rates.SetItem(0, sample.Rates[0] with { Speed = 120m }) };
Check(Observe(faster).Output == 52800m && full.Hits == 2, "speed edit invalidates");
var scaled = faster with { Rates = faster.Rates.SetItem(0, faster.Rates[0] with { Speed = 120.0m }) };
var rescaled = faster with { Rates = faster.Rates.SetItem(0, faster.Rates[0] with { Speed = 120.00m }) };
int before = exact.Hits;
Observe(scaled);
Observe(rescaled);
Check(scaled.Rates.SequenceEqual(rescaled.Rates) && exact.Hits == before, "decimal scale may not be discarded");
Observe(rescaled with { Rates = [.. rescaled.Rates] });
Check(exact.Hits == before + 1, "exact rates should survive a rebuilt array");
var stopped = sample with { Machines = sample.Machines.SetItem(0, sample.Machines[0] with { Uptime = 0m }) };
Observe(stopped);
Check(Observe(stopped with { Price = 40m }).UnitCost == null, "no output");
Observe(sample);
foreach (var bad in new Draft[] {
    sample with { Price = decimal.MaxValue }, sample with { Price = -1m }, sample with { Price = .00001m },
    sample with { Products = [] }, sample with { Products = [sample.Products[0] with { Code = "B" }] },
    sample with { Shifts = [new(1, 10, 9)] }, null!
})
{
    var expected = Failure(Plant.Calculate, bad);
    foreach (var route in routes) Check(Failure(route, bad) == expected, "changed exception");
}
foreach (var price in new[] { 0m, -0.00m, 1.000000m, 1_000_000m, 10.1234m }) Observe(sample with { Price = price });
var a = full.Calculate(sample);
var b = full.Calculate(sample);
Check(!ReferenceEquals(a.Steps, b.Steps) && !ReferenceEquals(a.Steps[0], b.Steps[0]), "result ownership");
for (int i = 0; i < 256; ++i)
{
    var d = (i % 8 < 4 ? sample : faster) with { Price = i / 100m };
    if (i % 17 == 0) d = d with { Rates = [.. d.Rates] };
    Observe(d);
}
Console.WriteLine($"PASS factory full hits={full.Hits} revalidations={full.Revalidations}, " +
                  $"immutable hits={weak.Hits} revalidations={weak.Revalidations}, no-evidence hits={none.Hits}");

if (args.Contains("--check")) return;
var prices = Enumerable.Range(0, 32).Select(i => sample with { Price = 20m + i }).ToArray();
Run("factory-cold", prices, cold: true);
Run("factory-recheck", prices, recheck: true);
Run("factory-price", prices);
Run("factory-products", [sample, renamed]);
Run("factory-mixed", prices.Select((d, i) => i % 8 < 4 ? d : d with { Rates = faster.Rates }).ToArray());
Run("factory-speed", [sample, faster]);

static void Run(string name, Draft[] inputs, bool cold = false, bool recheck = false)
{
    var mode = recheck ? Evidence.Immutable : Evidence.Full;
    var cached = new Automatic(mode);
    var manual = new Manual(recheck);
    Draft At(int index) => inputs[index % inputs.Length];
    Measure.Run(name, 1024,
        i => Digest(Plant.Calculate(At(i))),
        i => Digest((cold ? new Automatic(mode) : cached).Calculate(At(i))),
        i => Digest((cold ? new Manual(recheck) : manual).Calculate(At(i))),
        fastRepeats: name=="factory-price" ? 32 : 1);
}

static long Digest(Result r) => r.Output.GetHashCode() ^ r.Energy.GetHashCode() ^ r.UnitCost.GetHashCode() ^ r.Steps.Count;
static void Check(bool ok, string why)
{
    if (!ok) throw new Exception(why);
}
static string Failure(Func<Draft, Result> run, Draft input)
{
    try { run(input); }
    catch (ArgumentException e) { return $"{e.GetType().Name}:{e.ParamName}:{e.Message}"; }
    throw new Exception("invalid draft was silently accepted");
}
static void Equal(Result a, Result b)
{
    static bool Bits(decimal x, decimal y) => decimal.GetBits(x).SequenceEqual(decimal.GetBits(y));
    Check(a.Minutes == b.Minutes && Bits(a.Output, b.Output) && Bits(a.Energy, b.Energy) &&
          a.UnitCost.HasValue == b.UnitCost.HasValue && Bits(a.UnitCost ?? 0, b.UnitCost ?? 0) &&
          a.Steps.SequenceEqual(b.Steps) && a.Steps.Zip(b.Steps).All(p => Bits(p.First.Capacity, p.Second.Capacity)),
          "inconsistent preview");
}
