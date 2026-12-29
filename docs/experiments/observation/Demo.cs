using System.Text.Json;

internal static class Demo
{
    // Only the eight seats around the middle can change. All other seats are taken.
    // Generate all 256 outcomes from the actual million-element C# models.
    public static void Write(string output)
    {
        var three = Examples.Seats().Compile();
        var four = new Window(4, w => !w.Contains(false)).Compile();
        var reuse = new Reuse(three, four, 4);
        var initial = Row.Build(new bool[1_000_000], three);
        var writer = new Tracked4(initial);
        var q4 = Question4.Where(w => !w.Contains(false));
        var rows = new List<int[]>();
        for (int mask = 0; mask < 256; mask++)
        {
            var row = initial;
            var updated = writer;
            for (int i = 0; i < 8; i++)
            {
                if ((mask & (128 >> i)) == 0) continue;
                row = row.Set(499_996 + i, true);
                updated = updated.Set(499_996 + i, true);
            }
            bool answer = row.Ask(reuse, out int read, out int visits);
            if (answer != row.AnyRun(4) || row.Found != row.AnyRun(3) ||
                updated.Seen.Any(q4) != answer || updated.Seen != Seen4.Read(row))
                throw new InvalidOperationException($"Demo mismatch at {mask}.");
            rows.Add([row.Found ? 1 : 0, answer ? 1 : 0, read, visits, updated.Seen.Bits]);
        }
        // Check the three shortcuts against their intended positions, not just final availability.
        if (rows[112] is not [1, 0, 62, 29, _] || rows[56] is not [1, 0, 0, 3, _] ||
            rows[60] is not [1, 1, 0, 3, _])
            throw new InvalidOperationException("Seat placement or tree layout changed.");
        var template = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Demo.html"));
        using var file = new FileStream(output, FileMode.CreateNew, FileAccess.Write);
        using var text = new StreamWriter(file);
        text.Write(template.Replace("__OUTCOMES__", JsonSerializer.Serialize(rows)));
    }
}
