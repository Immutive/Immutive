var order = new Order(Shared<Line>.Create(1_000_000, _ => new Line(100m, 2, 0)));
var a = Pricing.Capture(order);
var next = order with { Lines = order.Lines.SetItem(123456, new Line(100m, 3, 0)) };
var b = a.Update(next);
Console.WriteLine($"Read {Pricing.Reads}: {a.Total} → {b.Total}, {b.Stats}");
Checks.Run();
var traces = Demo.Run(order, a);
NumericChecks.Run();
if (args.Contains("--bench")) Bench.Run(order, a);
var trials = Demand.Run(order, a);

if (args is ["--export", var path, ..])
{
    string Read(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, name));
    var json = System.Text.Json.JsonSerializer.Serialize(new { traces, trials });
    var view = Read("console.html").Replace("/*DATA*/null", json);
    var html = Read("offline.html").Replace("LIVE LAB　·　288", "PURITY　·　291")
        .Replace("生放送の進行表", "100万件の明細と差分計算").Replace("<!--console-->", view);
    File.WriteAllText(path, html);
    if (args is [_, _, "--embed", var fragment, ..]) File.WriteAllText(fragment, view);
}
