using System.Collections.Immutable;
using System.Text.Json;
using static Guard;

if (args.Length == 0) throw new ArgumentException("New dir [--offline | --large] [--html file]");
string root = Path.GetFullPath(args[0]);
bool offline = args.Contains("--offline");
int html = Array.IndexOf(args, "--html");
var old = JsonSerializer.Deserialize<Rule>(Read("legacy-rule.json"))!;
var questions = Question.All();
var examples = new List<Witness>();
var cases = new Dictionary<(string id,string rule), List<View>>();
var batch = new Expect(Scope.Expected("batch"), 6, old);
Checks.Compatibility(Record.Load(Read("batch.Indexed.json")), batch);
Checks.CrossCheck(batch, questions);
int decisions = 0, ambiguous = 0;
foreach (string id in new[] { "batch", "wide", "empty" })
{
    var current = new Expect(Scope.Expected(id), id == "empty" ? 0 : 6, old);
    foreach (var kind in Enum.GetValues<Detail>())
    {
        string file = $"{id}.{kind}.json";
        byte[] bytes = Read(file);
        var packet = Record.Load(bytes);
        foreach (var question in questions)
        {
            var plan = new Plan(packet, current, question.Query);
            Invoice[]? low = null, high = null;
            if (plan.DecidedOffline)
            {
                plan.Finish((_, _) => throw new InvalidOperationException("Unexpected source access"));
                decisions++;
            }
            else
            {
                low = plan.Example(false);
                high = plan.Example(true);
                Require(CheckWitness(low, plan.Min) != CheckWitness(high, plan.Max));
                // Replay each intermediate point offered by the HTML slider too.
                var mixed = low.ToArray();
                int next = plan.Min;
                for (int i = 0; i < mixed.Length; i++)
                {
                    if (low[i] == high[i]) continue;
                    mixed[i] = high[i];
                    if (++next < plan.Max) CheckWitness(mixed.ToArray(), next);
                }
                Require(next == plan.Max);
                ambiguous++;
            }
            if (offline) continue;

            // The callback is the only data access used for the transfer.
            // Load the complete input separately AFTERWARD, as an oracle.
            int reads = 0;
            var result = plan.Finish((start, n) =>
            {
                reads += n;
                return question.Count(ReadRows(id, start, n), 0, n);
            });
            var raw = ReadRows(id, 0, current.Length);
            int count = question.Count(raw, 0, raw.Length);
            Require(reads == result.Reads && plan.Min <= count && count <= plan.Max);
            Require(result.Value == question.Full(raw) && result.Value == question.Answer(count));
            var key = (id, question.Query.Rule.Name);
            if (!cases.TryGetValue(key, out var views)) cases.Add(key, views = []);
            views.Add(new View(kind, bytes.Length, question, result, low, high));
            if (id == "batch" && kind == Detail.Indexed)
                Console.WriteLine($"{key}: [{plan.Min},{plan.Max}] reads={reads} answer={question.Display(result.Value)}");

            int CheckWitness(Invoice[] rows, int end)
            {
                var input = rows.ToImmutableArray();
                Require(question.Count(input, 0, rows.Length) == end);
                int answer = question.Full(input);
                Require(answer == question.Answer(end));
                var check = Record.Capture(current.Source, old, kind, rows.Length, packet.PageSize, i => old.Code(rows[i]));
                Require(check.Bytes().SequenceEqual(bytes));
                examples.Add(new Witness(file, rows));
                return answer;
            }
        }
    }
}
File.WriteAllBytes(Path.Combine(root, "examples.json"), JsonSerializer.SerializeToUtf8Bytes(examples,
    new JsonSerializerOptions { IgnoreReadOnlyProperties = true }));
Console.WriteLine($"Small inputs: {decisions} decided without rows, {ambiguous} ambiguous pairs, {examples.Count} examples including intermediates. Offline={offline}.");
if (offline) return;
if (args.Contains("--large"))
{
    foreach (string id in new[] { "cluster", "spread" })
    {
        var expected = new Expect(Scope.Expected(id), 1_000_000, old);
        var rows = ReadRows(id, 0, expected.Length);
        var question = questions.Single(q => q.Query == ReviewDerived.Revised);
        int full = question.Full(rows);
        Require(full == 1);
        Require(question.Count(rows, 0, rows.Length) == full);
        Console.WriteLine($"{id} full LINQ={Timing.Median(() => question.Full(rows), 3):F3}ms, " +
            $"full generated={Timing.Median(() => question.Count(rows, 0, rows.Length), 3):F3}ms, result={full}");
        foreach (var kind in Enum.GetValues<Detail>())
        {
            var bytes = Read($"{id}.{kind}.json");
            Plan Prepare() => new(Record.Load(bytes), expected, question.Query);
            var plan = Prepare();
            Result Finish() => plan.Finish((start, length) => question.Count(rows, start, length));
            var result = Finish();
            int target = kind == Detail.Indexed || kind == Detail.Pages && id == "cluster" ? 4096 : rows.Length;
            Require(result.Value == full && result.Reads == target,
                $"{id} {kind} result={result.Value}, rows={result.Reads}, expected rows={target}");
            Console.WriteLine($"{id} {kind} JSON={bytes.Length}B [{plan.Min},{plan.Max}] " +
                $"plan={Timing.Median(Prepare, 12):F3}ms finish={Timing.Median(Finish, 5):F3}ms " +
                $"pages={result.Pages} rows={result.Reads}");
            if (kind is Detail.Pages or Detail.Indexed)
            {
                var packed = Read($"{id}.{kind}.pack");
                Plan Unpack() => new(Packed.Read(packed), expected, question.Query);
                Require(Packed.Read(packed).Bytes().SequenceEqual(bytes));
                Require(Unpack().Finish((s,n) => question.Count(rows, s, n)) == result);
                Console.WriteLine($"  packed={packed.Length}B plan={Timing.Median(Unpack, 12):F3}ms");
            }
            if (!cases.TryGetValue((id, "Revised"), out var views)) cases.Add((id, "Revised"), views = []);
            views.Add(new View(kind, bytes.Length, question, result, null, null));
        }
    }
}
if (html >= 0)
{
    foreach (var kind in Enum.GetValues<Detail>())
    {
        try
        {
            _ = new Plan(Record.Load(Read($"batch.{kind}.json")),
                batch with { Source = batch.Source with { Revision = "v18" } }, ReviewDerived.Revised);
            throw new InvalidOperationException("Stale record was used");
        }
        catch (InvalidDataException) { }
    }
    Demo.Write(args[html+1], cases, old, id => Record.Load(Read($"{id}.Total.json")).Groups[0][1]);
}

byte[] Read(string file) => File.ReadAllBytes(Path.Combine(root, file));
ImmutableArray<Invoice> ReadRows(string id, int start, int n)
{
    using var reader = new BinaryReader(File.OpenRead(Path.Combine(root, "store", id + ".bin")));
    reader.BaseStream.Position = 9L * start;
    var rows = ImmutableArray.CreateBuilder<Invoice>(n);
    for (int i = 0; i < n; i++)
        rows.Add(new(reader.ReadInt32(), reader.ReadInt32(), reader.ReadBoolean()));
    return rows.MoveToImmutable();
}
