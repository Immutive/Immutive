using System.Text.Json;
using static Studio;

// Materialise all 32 x 32 transitions. No scheduler, C# evaluator or approval
// policy in the view. A click selects a transition between immutable versions.
internal static class Export
{
    private const Node Crew = Node.Picture | Node.Sound | Node.Monitor;

    private static object Row(Snapshot a, Show edit)
    {
        var b = a.Update(edit);
        var pending = a.Approve(Crew).Pending(b);
        // Keep every crew observation that agrees at the two endpoints.
        var batches = a.Split(edit, Crew & ~pending)!;
        return new { b.Ran, b.Changed, b.Parallelizable, pending, batches, conservative = a.UpdateStatic(edit).Ran };
    }

    public static void Write(string path, bool fragment)
    {
        var shows = Enumerable.Range(0, 32).Select(i => new Show(
            (i & 1) == 0 ? 3 : 2, (i & 2) == 0 ? 3 : 4, (i & 4) == 0 ? 3 : 4,
            (i & 8) != 0, (i & 16) == 0 ? 0 : 5, 10)).ToArray();
        var snapshots = shows.Select(Capture).ToArray();
        Node[] order = [Node.Start, Node.Picture, Node.Sound, Node.Monitor, Node.End, Node.Fits];
        var data = new
        {
            nodes = order.Select(n => new { bit = n, stage = Stage(n) }),
            states = snapshots.Select(a => new
            {
                values = new[] { $"{a.Start}分", $"{a.Picture}分", $"{a.Sound.Start}分〜{a.Sound.Start + a.Sound.Duration}分",
                    $"{a.Monitor / 60}:{a.Monitor % 60:00}", $"{a.End}分", a.Fits ? "枠内" : "超過" },
                reads = a.Reads(Node.Monitor),
                edits = shows.Select(s => Row(a, s))
            })
        };
        string Read(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, name));
        string template = Read("console.html");
        if (!template.Contains("/*DATA*/null")) throw new InvalidDataException("Missing transition data");
        string view = template.Replace("/*DATA*/null", JsonSerializer.Serialize(data));
        if (!fragment)
        {
            view = Read("offline.html").Replace("LIVE LAB　·　288", "DEPENDENCIES　·　290")
                .Replace("<!--console-->", view);
        }
        File.WriteAllText(path, view);
        Console.WriteLine($"Exported {shows.Length * shows.Length} transitions to {path}");
    }
}
