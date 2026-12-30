// Substitute as Program.cs in a disposable copy of the app. Test both JSON formats directly.
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using ConfigurationEditor;
using Immutive.StructuralView;

var table = StructurePath.Root.AppendMember("Queues");
var clock = Stopwatch.StartNew();
int cases = 0, rejected = 0, wrong = 0, lost = 0, invalid = 0, migrations = 0;
foreach (int version in new[] { 1, 2 })
{
    var header = version == 1 ? """{"version":1,"capacity":5""" :
        """{"version":2,"pool":{"minimum":1,"capacity":5}""";
    var book = new Revisions();
    foreach (int key in new[] { 7, 8 })
    foreach (bool reverse in new[] { false, true })
    foreach (var name in new[] { "A", " ", "🤖", new string('x', 39) + "🤖" })
    foreach (int slots in new[] { 0, 1, 4, 5, 6, 65 })
    foreach (int last in new[] { 0, 1 })
    {
        var a = new QueueRule(7, name, slots);
        var b = new QueueRule(key, "B", 1);
        var c = new QueueRule(9, "C", last);
        QueueRule[] rows = reverse ? [b,a,c] : [a,b,c];
        string json = header + ",\"queues\":" + JsonSerializer.Serialize(rows, JsonSerializerOptions.Web) + "}";
        var value = Documents.Import(Encoding.UTF8.GetBytes(json), out var issues);
        bool duplicate = key == 7, nameBad = name is not ("A" or "🤖");
        bool accept = !duplicate && !nameBad && slots is >= 1 and <= 3 && last == 1;
        if (accept != (value is not null)) throw new Exception(json);
        cases++;
        if (value is null)
        {
            rejected++;
            bool Has(string code, StructurePath target, int? n = null) =>
                issues.Any(i => i.Code == code && i.Paths.SequenceEqual([target]) && i.Value == n);
            if (duplicate && !Has("QueueId", table, 7) ||
                last == 0 && !Has("Slots", table.AppendKey(9).AppendMember("Slots"), 0))
                throw new Exception("Independent cause lost " + json);
            bool ambiguous = duplicate && issues.SelectMany(i => i.Paths)
                .Any(path => path is [_, {Key: 7}, _]);
            bool missing = nameBad && issues.All(i => i.Code != "QueueName") ||
                slots is 0 or 65 && issues.All(i => i.Code != "Slots" || i.Value != slots) ||
                slots == 6 && issues.All(i => i.Code != "QueueCapacity");
            if (ambiguous) wrong++;
            if (missing) lost++;
            if (ambiguous || missing) invalid++;
            if (duplicate && name == " " && slots == 65 && last == 0)
                Console.WriteLine($"v{version} reverse={reverse}: " +
                    string.Join(" ", issues.Select(i => i.Code + "@" + i.Paths[0])));
            continue;
        }
        if (value.Pool.Minimum != 1 || value.Pool.Capacity != 5 || !value.Queues.SequenceEqual(rows))
            throw new Exception("Shape changed");
        book.Apply(value);
        int[] plan = reverse ? [key, 7, 9] : [7, key, 9]; // the only accepted sampled slot count is 1
        var bytes = Documents.Export(value);
        if (!book.DispatchOrder.SequenceEqual(plan) || Documents.Import(bytes) != value ||
            JsonDocument.Parse(bytes).RootElement.GetProperty("version").GetInt32() != 2)
            throw new Exception("Order or history changed");
        migrations++;
    }
    foreach (var slots in new[] { "1.0", "\"1\"", "null", "2147483648" })
    {
        var wire = header + ",\"queues\":[{\"id\":1,\"name\":\"A\",\"slots\":" + slots + "}]}";
        if (Documents.Import(Encoding.UTF8.GetBytes(wire)) is not null) throw new Exception(wire);
    }
}
Console.WriteLine($"cases={cases} rejected={rejected} migrated={migrations} type-rejected=8 ambiguous={wrong} missing={lost} bad={invalid} time={clock.Elapsed.TotalMilliseconds:F2}ms");
return invalid == 0 ? 0 : 1;
