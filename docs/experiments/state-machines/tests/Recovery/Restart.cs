using Immutive.StateMachines;
using System.Text.Json;
using System.Text.Json.Serialization;
using Entry = Immutive.StateMachines.Checkpoint<int, int, int>;

// Test harness only. A single process owns the directory. Exit occurs strictly
// between completed writes, so this makes no claim about torn files or media.
internal static class Restart
{
    private static readonly JsonSerializerOptions Json = new() { Converters = { new JsonStringEnumConverter() } };

    public static void Run(string[] args)
    {
        if (args.Length != 2 || !File.Exists(".recovery-test") || args[0] is not ("cut" or "restart"))
            throw new ArgumentException("Use restart.py to run the process test");
        var port = new Port(Enum.Parse<ReplaySafety>(args[1]));
        if (File.Exists("local.json"))
            port.Saved = JsonSerializer.Deserialize<Entry>(File.ReadAllBytes("local.json"), Json);
        if (File.Exists("external.json"))
            port.Writes = JsonSerializer.Deserialize<int>(File.ReadAllBytes("external.json"));
        port.OnBoundary = point =>
        {
            if (point == "after effect")
            {
                Replace("external.json", port.Writes);
                if (args[0] == "cut") Environment.Exit(73);
            }
            else if (point.StartsWith("after ", StringComparison.Ordinal))
                Replace("local.json", port.Saved);
        };

        var result = args[0] == "cut"
            ? port.Start().Submit(Port.Key, 8, 3)
            : port.Start().Resume(Port.Key);
        Console.WriteLine($"{result.Status} {result.State} {port.Decisions} {port.Sends}");
    }

    private static void Replace<T>(string path, T value)
    {
        using (var file = new FileStream(path + ".new", FileMode.CreateNew, FileAccess.Write))
        {
            JsonSerializer.Serialize(file, value, Json);
            file.Flush(flushToDisk: true);
        }
        File.Move(path + ".new", path, overwrite: true);
    }
}
