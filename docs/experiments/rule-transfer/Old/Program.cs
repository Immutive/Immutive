using System.Collections.Immutable;
using System.Text.Json;
using static Guard;

if (args.Length < 1) throw new ArgumentException("Old dir [--check|--large]");
string root = Path.GetFullPath(args[0]);
Directory.CreateDirectory(root);
var rule = ReviewDerived.Cases;

if (args.Contains("--check"))
{
    var tests = JsonSerializer.Deserialize<Witness[]>(File.ReadAllBytes(Path.Combine(root, "examples.json")))!;
    Require(tests.Length >= 2);
    foreach (var test in tests)
    {
        var bytes = File.ReadAllBytes(Path.Combine(root, test.File));
        var stored = Record.Load(bytes);
        var rows = test.Rows.ToImmutableArray();
        var observed = Capture(rows, stored.Source, stored.Kind, stored.PageSize);
        Require(observed.Bytes().SequenceEqual(bytes), "Witness does not reproduce the old bytes");
        Require(Review.Cases(rows) == Count(observed), "Old C# disagrees on the witness");
    }
    Console.WriteLine($"Old replayed {tests.Length} witnesses with identical observation bytes.");
    return;
}

File.WriteAllBytes(Path.Combine(root, "legacy-rule.json"), JsonSerializer.SerializeToUtf8Bytes(rule.Rule));
Invoice[] small = [
    new(8_000, 3, true), new(8_000, 0, false),
    new(25_000, 3, false), new(12_000, 1, true),
    new(40_000, 0, false), new(9_999, 3, true)
];
Save("batch", small.ToImmutableArray(), 2);
Save("wide", ImmutableArray.Create<Invoice>(
    new(10_000, 1, true), new(50_000, 3, true),
    new(20_000, 2, false), new(10_000, 4, false),
    new(9_999, 5, true), new(18_000, 0, false)), 2);
Save("empty", [], 2);
if (args.Contains("--large"))
{
    const int n = 1_000_000;
    foreach (bool scattered in new[]{ false, true })
    {
        var raw = new Invoice[n];
        Array.Fill(raw, new Invoice(8000, 0, false));
        for (int i = 0; i < 4096; i++)
        {
            // Include both endpoints so even the short last page contains a candidate.
            int position = scattered ? (int)((long)i * (n - 1) / 4095) : i;
            raw[position] = new(i == 4095 ? 25_000 : 12_000, 3, (i & 1) == 0);
        }
        Save(scattered ? "spread" : "cluster", raw.ToImmutableArray(), 256);
    }
}

Record Capture(ImmutableArray<Invoice> rows, Scope source, Detail kind, int size) =>
    Record.Capture(source, rule.Rule, kind, rows.Length, size, i => rule.Code(rows[i]));

int Count(Record packet) => packet.Groups.Sum(g => packet.Kind == Detail.Total ? g[1] :
    g.Select((count,index) => count * rule.Rule.Hit(rule.Rule.Signatures[index])).Sum());

void Save(string id, ImmutableArray<Invoice> rows, int pageSize)
{
    var scope = Scope.Expected(id);
    int expected = Review.Cases(rows);
    var raw = Path.Combine(root, "store");
    Directory.CreateDirectory(raw);
    using (var file = new BinaryWriter(File.Create(Path.Combine(raw, id + ".bin"))))
    {
        foreach (var row in rows)
        {
            file.Write(row.Yen); file.Write(row.Days); file.Write(row.Flag);
        }
    }
    foreach (var kind in Enum.GetValues<Detail>())
    {
        var packet = Capture(rows, scope, kind, pageSize);
        Require(Count(packet) == expected);
        byte[] bytes = packet.Bytes();
        File.WriteAllBytes(Path.Combine(root, $"{id}.{kind}.json"), bytes);
        if (rows.Length >= 1_000_000)
        {
            var time = Timing.Median(() => Capture(rows, scope, kind, pageSize).Bytes(), 3);
            Console.WriteLine($"{id} {kind} N={rows.Length} old={expected} JSON={bytes.Length}B capture+encode={time:F3}ms");
            if (kind is Detail.Pages or Detail.Indexed)
            {
                byte[] Pack() => Packed.Write(Capture(rows, scope, kind, pageSize));
                var packed = Pack();
                File.WriteAllBytes(Path.Combine(root, $"{id}.{kind}.pack"), packed);
                Console.WriteLine($"  packed={packed.Length}B capture+encode={Timing.Median(Pack, 3):F3}ms");
            }
        }
    }
}
