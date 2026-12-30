using FactorySimulator;
using System.Globalization;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
Probe.Indexed = true;
await Checks.Run();
GridChecks.Run();

Console.WriteLine("machines products mode n ms/edit inclPending_ms B/edit samples_ms/edit");
foreach (var (machines, products, edits) in new[] {
    (2, 2, 128), (8, 32, 32), (32, 8, 32), (32, 128, 8),
    (64, 4, 32), (64, 64, 8), (128, 2, 32), (128, 32, 8), (256, 16, 4), (1024, 4, 2) })
{
    var original = Workload.Create(machines, products);
    Cell end = new("Shifts", 1, "End");
    var rows = new[] { new List<(double Edit, double Total, long Bytes)>(), new() };
    for (int round = -1; round < 6; ++round)
    for (int j = 0; j < 2; ++j)
    {
        int k = (round + j) & 1;
        Probe.Indexed = k == 1;
        var editor = new Editor(original);
        var allocated = GC.GetAllocatedBytesForCurrentThread();
        double edit = 0;
        var start = Probe.Start();
        for (int i = 0; i < edits; ++i)
        {
            var begin = Probe.Start();
            editor.Set(end, i % 2 == 0 ? "1080" : "1081");
            edit += Probe.Elapsed(begin);
            if (editor.Held || editor.Pending.Count != 1 ||
                editor.Preview.Output != 50m * machines * (540 + i % 2))
                throw new Exception("Wrong update");
        }
        double elapsed = Probe.Elapsed(start);
        long bytes = GC.GetAllocatedBytesForCurrentThread() - allocated;
        if (round >= 0) rows[k].Add((edit/edits, elapsed/edits, bytes/edits));
    }
    for (int k = 0; k < 2; k++)
    {
        var batch = rows[k];
        var edit = Middle(batch.Select(r => r.Edit));
        var total = Middle(batch.Select(r => r.Total));
        var bytes = Middle(batch.Select(r => (double)r.Bytes));
        Console.WriteLine($"{machines} {products} {(k == 0 ? "full" : "index")} {edits} {edit:F4} {total:F4} {bytes:F0} " +
            string.Join(" ", batch.Select(r => r.Edit.ToString("F4"))));
    }
}

static double Middle(IEnumerable<double> input) => input.Order().Skip(2).Take(2).Average();
