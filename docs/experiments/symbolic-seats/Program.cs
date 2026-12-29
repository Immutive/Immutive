using System.Text;
using System.Text.Json;

// Local pipe. The expression tree and delegate come from one checked source.
// A failed bind must never leave an old implementation available for replay.
internal static class Program
{
    static Compiled? current;

    public static void Main()
    {
        while (Console.ReadLine() is string line)
        {
            using var request = JsonDocument.Parse(line);
            try { Console.WriteLine(JsonSerializer.Serialize(Handle(request.RootElement))); }
            catch (InvalidDataException e) { Console.WriteLine(JsonSerializer.Serialize(new { unknown = e.Message })); }
        }
    }

    static object Handle(JsonElement args)
    {
        if (args.TryGetProperty("source", out var source))
        {
            current = null;
            current = Extract.Bind(source.GetString()!);
            return current.Ir;
        }
        if (args.TryGetProperty("census", out var table))
        {
            ExtractTests.Run();
            var stdout = Console.Out;
            using var report = new StringWriter();
            try
            {
                Console.SetOut(report);
                Census.Run(table.Deserialize<int[][]>()!, args.GetProperty("capped").Deserialize<string[]>()!,
                    args.GetProperty("free").Deserialize<string[]>()!);
            }
            finally { Console.SetOut(stdout); }
            return report.ToString().Trim();
        }
        var step = current?.Step ?? throw new InvalidDataException("No binding.");
        if (args.TryGetProperty("rows", out var rows))
            return rows.EnumerateArray().Select(row =>
            {
                try
                {
                    var (f, r, ok) = step(row[0].GetInt32(), row[1].GetInt32(), row[2].GetBoolean());
                    return (object)new object[] { f, r, ok };
                }
                catch (ArithmeticException e) { return e.GetType().Name; }
            }).ToArray();
        int free = 2, revision = 0;
        var replies = new StringBuilder();
        foreach (var c in args.GetProperty("word").GetString()!)
        {
            if (c != 'A' && c != 'B') throw new InvalidDataException("Bad command");
            try
            {
                (free, revision, bool ok) = step(free, revision, c == 'A');
                replies.Append(ok ? '1' : '0');
            }
            catch (ArithmeticException e) { return replies + "/" + e.GetType().Name; }
        }
        return replies.ToString();
    }
}
