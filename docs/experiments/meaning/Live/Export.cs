using System.Text.Json;

// All decisions in the demo are materialized by the same code as the CLI.
// No solver, deadlines, merge rules or approval dependencies in the view.
internal static class Export
{
    static object Map(Rundown rules, int requested)
    {
        Extra wanted = (Extra)requested;
        var ticket = Ticket.TryCreate(rules, wanted);
        var options = new int[8][];
        var swaps = new Exchange[8][];
        for (int p = 0; p <= requested; p++)
            if ((p & ~requested) == 0)
            {
                options[p] = rules.Options(wanted, (Extra)p).Select(x => (int)x).ToArray();
                if (ticket != null) swaps[p] = [.. Exchange.Find(ticket, (Extra)p)];
            }
        int[] minutes = [Rundown.Minutes(wanted, Extra.Opening), Rundown.Minutes(wanted, Extra.Talk),
                         Rundown.Minutes(wanted, Extra.Song)];
        var problem = rules.Explain(wanted);
        return new { minutes, valid = ticket != null, swaps, options,
            late = problem.HasFlag(Problem.Cue), over = problem.HasFlag(Problem.End),
            changed = problem.HasFlag(Problem.Promise) };
    }

    public static void Write(string path, bool fragment)
    {
        Dictionary<string, object[]> rows = [];
        var masks = Enumerable.Range(0, 8).ToArray();
        for (int end = 8; end <= 11; end++)
        for (int cue = 5; cue <= 7; cue++)
        for (int promise = 0; promise < 2; promise++)
        {
            var show = new Rundown(end, cue, promise == 1);
            rows[$"{end}/{cue}/{promise}"] = masks.Select(m => Map(show,m)).ToArray();
        }
        var all = new Rundown(11,7,false);
        var tickets = masks.Select(m => Ticket.TryCreate(all, (Extra)m)!).ToArray();
        var retain = tickets.Select(old =>
            tickets.Select(t => new Review().Sound(old).Picture(old).Retained(t)).ToArray()).ToArray();
        var next = new[] {0, 1, 2, 3, 7}.ToDictionary(n => n, Flow.Next);
        var json = JsonSerializer.Serialize(new { rows, retain, next });
        string template = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "console.html"));
        if (!template.Contains("/*DATA*/null")) throw new InvalidDataException("Missing decision table");
        string html = template.Replace("/*DATA*/null", json);
        if (!fragment)
        {
            var shell = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "offline.html"));
            html = shell.Replace("<!--console-->", html);
        }
        File.WriteAllText(path, html);
        Console.WriteLine($"Exported {rows.Count * masks.Length} cases to {path}");
    }
}
