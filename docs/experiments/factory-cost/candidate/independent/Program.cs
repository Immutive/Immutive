using System.Collections.Immutable;
using System.Text.Json;
using FactorySimulator;
using System.Globalization;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
int rows = 0, valid = 0, invalid = 0, histories = 0;
void Require(bool allowed, string msg)
{
    if (!allowed) throw new Exception(msg);
}
var assembly = typeof(Factory).Assembly;
Console.Error.WriteLine($"{assembly.Location} {assembly.ManifestModule.ModuleVersionId}");
Draft Sample(int m, int p)
{
    var machine = Enumerable.Range(0, m).Select(k => new MachineRow(1000000000 - 3 * k, k % 2 == 0 ? 13 : 47, $"M{k}", 100m, 2m)).ToImmutableArray();
    ProductRow[] products = [.. Enumerable.Range(0, p).Select(k => new ProductRow(k + 1, k == 0 ? "A" : k == 1 ? "a" : $"Z{k}", $"n{k}"))];
    return Factory.Sample() with
    {
        Steps = [new(47, 1, "Y"), new(13, 1, "X")],
        Machines = machine,
        Rates = [.. from j in Enumerable.Range(0, p).Reverse() from i in Enumerable.Range(0, m).Reverse() select new RateRow(11 + 2 * (i * p + j), machine[i].Id, products[j].Code, 1 + j)],
        Products = [.. products.Reverse()]
    };
}

void CheckValid(string label, Draft x)
{
    var issues = Factory.Validate(x);
    Require(issues.Count == 0, label + " validation " + JsonSerializer.Serialize(issues));
    var edited = Factory.Build(x).Edit();
    void Order(Draft y)
    {
        Require(y.Price == x.Price && y.Lines.SequenceEqual(x.Lines) && y.Steps.SequenceEqual(x.Steps) &&
          y.Products.SequenceEqual(x.Products) && y.Machines.SequenceEqual(x.Machines) && y.Rates.SequenceEqual(x.Rates) &&
          y.Breaks.SequenceEqual(x.Breaks) && y.Shifts.SequenceEqual(x.Shifts), label + " editor order");
    }
    Order(edited);
    var wire = Documents.Export(x);
    Order(Documents.Import(wire)!);
    var output = Factory.Calculate(x);
    // Independent capacities by scanning rate rows exactly once.
    var machines = x.Machines.ToDictionary(m => m.Id);
    var capacity = new Dictionary<int, decimal> { { 13, 0m }, { 47, 0m } };
    foreach (var rate in x.Rates) if (rate.Product == x.Lines.Single().Product)
    {
        var machine = machines[rate.MachineId];
        capacity[machine.StepId] += machine.Uptime * rate.Speed / 100m;
    }
    decimal bottleneck = capacity.Values.Min(), energy = x.Machines.Sum(m => m.Power * m.Uptime) * 8m / 100m;
    var expected = x.Steps.Select(s => new StepResult(s.Id, capacity[s.Id], capacity[s.Id] == bottleneck));
    Require(output.Steps.SequenceEqual(expected) && output.Minutes == 480 && output.Output == 480m * bottleneck &&
      output.Energy == energy && output.UnitCost == (bottleneck == 0m ? null : energy * x.Price / output.Output), label + " calculation");
    Console.WriteLine(label + " " + JsonSerializer.Serialize(output) + " " + wire);
    valid++; rows++;
}

void Reject(string label, Draft x, params (string Table, int Key, string Field)[] targets)
{
    var issues = Factory.Validate(x);
    Require(issues.Count != 0, label + " accepted");
    if (targets.Length > 0) Require(issues.Select(p => (p.Table, p.Id, p.Field)).SequenceEqual(targets), label + " targets " + JsonSerializer.Serialize(issues));
    try { Factory.Build(x); throw new Exception(label + " built"); }
    catch (ArgumentException e) { Require(e.ParamName == "draft" && e.Message.Contains(issues[0].En), label + " reason"); Console.WriteLine(label + " " + JsonSerializer.Serialize(issues) + " " + e.Message); }
    invalid++; rows++;
}

void History(Draft d)
{
    var editor = assembly.GetType("FactorySimulator.Editor", true)!;
    var cell = assembly.GetType("FactorySimulator.Cell", true)!;
    object session = Activator.CreateInstance(editor, d)!;
    object? Invoke(string name, params object[] args) => editor.GetMethod(name)!.Invoke(session, args);
    T Field<T>(string name) => (T)editor.GetProperty(name)!.GetValue(session)!;
    void Set(string table, int key, string field, string value)
        => Invoke("Set", Activator.CreateInstance(cell, table, key, field)!, value);
    void See(bool held, decimal units)
    {
        var result = Field<Result>("Preview");
        Require(Field<bool>("Held") == held && result.Output == units, "history");
        Console.WriteLine($"editor {held} " + JsonSerializer.Serialize(result) + " " + JsonSerializer.Serialize(Field<IReadOnlyList<Problem>>("Problems")));
        histories++;
    }
    var initial = d.Machines.Length / 2 * 480m; // even count; both steps tied
    var r = d.Rates.Single(r => r.MachineId == d.Machines[0].Id && r.Product == "A");
    See(false, initial);
    Set("Rates", r.Id, "Speed", "0.5"); See(false, initial - 240m);
    Set("Rates", r.Id, "Product", "a"); See(true, initial - 240m);
    Invoke("Undo"); See(false, initial - 240m);
    Invoke("Redo"); See(true, initial - 240m);
    Invoke("Undo"); Set("Lines", 1, "Product", "a"); See(false, 2 * initial);
    Invoke("Rename", 2, "new"); See(false, 2 * initial);
    Invoke("Undo"); See(false, 2 * initial);
    Invoke("Cancel"); See(false, initial);
}

foreach (var (n, p) in new[] { (2, 2), (8, 2), (127, 2), (128, 2), (129, 2), (256, 16), (1024, 4) })
{
    var source = Sample(n, p);
    int a = source.Machines[0].Id, b = source.Machines[1].Id;
    string prefix = $"{n}x{p} ";
    var r = source.Rates.Single(r => r.MachineId == a && r.Product == "A");
    var s = source.Rates.Single(r => r.MachineId == b && r.Product == "A");
    var bad = source with { Rates = [.. source.Rates.Where(q => q != r && q != s)] };
    CheckValid(prefix + "tie", source);
    CheckValid(prefix + "case", source with { Lines = [new(1, "Line 1", "a")] });
    var changed = source with { Rates = source.Rates.Replace(r, r with { Speed = 0.0001m }) };
    CheckValid(prefix + "same id changed speed", changed);
    CheckValid(prefix + "same id changed machine", changed with { Rates = [.. changed.Rates.Select(q => q.Id == r.Id ? q with { MachineId = b } : q.Id == s.Id ? q with { MachineId = a } : q)] });
    CheckValid(prefix + "same id changed product", changed with { Rates = [.. changed.Rates.Select(q => q.MachineId != a ? q : q with { Product = q.Product == "A" ? "a" : q.Product == "a" ? "A" : q.Product })] });
    CheckValid(prefix + "restored", source);
    Reject(prefix + "missing", bad, ("Machines", a, ""), ("Lines", 1, "Product"), ("Machines", b, ""));
    Reject(prefix + "unknown", source with { Rates = source.Rates.Replace(r, r with { Product = "?", Speed = 0m, MachineId = -4 }) },
        ("Machines", a, ""), ("Lines", 1, "Product"), ("Rates", r.Id, "Speed"), ("Rates", r.Id, "MachineId"), ("Rates", r.Id, "Product"));
    Reject(prefix + "two invalid machines repeated", bad with { Rates = [.. bad.Rates, r with { MachineId = 0 }, s with { MachineId = 0 }] },
        ("Machines", a, ""), ("Lines", 1, "Product"), ("Machines", b, ""),
        ("Rates", r.Id, "MachineId"), ("Rates", s.Id, "MachineId"), ("Rates", r.Id, "Product"), ("Rates", s.Id, "Product"));
    foreach (var missing in new string?[] { null, "?" })
    {
        var same = source with { Lines = [new(1, "Line 1", missing!)], Rates = [.. source.Rates.Select(q => q.Product == "A" ? q with { Product = missing! } : q)] };
        Reject(prefix + "same unregistered " + (missing ?? "null"), same, [("Lines", 1, "Product"), .. same.Rates.Where(q => q.Product == missing).Select(q => ("Rates", q.Id, "Product"))]);
    }
    Reject(prefix + "repeated rate id", source with { Rates = source.Rates.Replace(r, r with { Id = s.Id }) }, ("Rates", 0, ""));
    Reject(prefix + "repeated machine id", source with { Machines = source.Machines.SetItem(0, source.Machines[1]) }, ("Machines", 0, ""));
    Reject(prefix + "default rates", source with { Rates = default }, ("Rates", 0, ""));
    Reject(prefix + "null rate row", source with { Rates = source.Rates.SetItem(0, null!) }, ("Rates", 0, ""));
    Reject(prefix + "no rates", source with { Rates = [] }, ("Rates", 0, ""));
    Reject(prefix + "missing step", bad with { Machines = bad.Machines.SetItem(0, bad.Machines[0] with { StepId = -1 }) },
        [.. (n == 2 ? new[] { ("Steps", 13, "") } : []), ("Machines", a, "StepId"), ("Machines", b, ""), ("Lines", 1, "Product")]);
    if (n == 128 || n == 2) History(source);
    if (n == 128)
    {
        var skewed = Sample(n, 128);
        skewed = skewed with { Rates = [.. skewed.Rates.Where(row => row.Product == "A" || row.MachineId == a)] };
        CheckValid(prefix + "uneven 128 and singles", skewed);
        var unicode = source with
        {
            Products = [new(1, "é", "A"), new(2, "e\u0301", "B")],
            Lines = [new(1, "Line", "e\u0301")],
            Rates = [.. source.Rates.Select(q => q with { Product = q.Product == "A" ? "é" : "e\u0301" })]
        };
        CheckValid(prefix + "ordinal unicode", unicode);
        CheckValid(prefix + "idle machines", source with { Machines = [.. source.Machines.Select(m => m with { Uptime = 0m })] });
        Reject(prefix + "over limit", source with { Rates = [.. Enumerable.Range(0, 4097).Select(i => new RateRow(1 + i, a, "A", 1m))] }, ("Rates", 0, ""));
    }
    if (n != 128 && n != 127 && n != 129) continue;
    var random = new Random(449 + n);
    for (int trial = 0; trial < 32; trial++)
    {
        var mixed = source with { Rates = [.. source.Rates.OrderBy(_ => random.Next())] };
        if (trial % 4 == 0) CheckValid(prefix + "interleaved" + trial, mixed);
        else
        {
            var flat = mixed.Rates.ToArray();
            for (int times = 0; times < 8; times++)
            {
                int position = random.Next(flat.Length);
                var rate = flat[position];
                flat[position] = random.Next(4) switch
                {
                    0 => rate with { Speed = -5m },
                    1 => rate with { Product = null! },
                    2 => rate with { Product = "unknown", MachineId = -2 },
                    _ => rate with { MachineId = source.Machines[0].Id, Speed = 0m }
                };
            }
            Reject(prefix + "interleaved" + trial, mixed with { Rates = [.. flat] });
        }
    }
}
Console.Error.WriteLine($"PASS {rows} cases: {valid} accepted, {invalid} rejected, {histories} extra editor states");
