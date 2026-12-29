internal static class Study
{
    public const int Depth = 4;
    public static readonly Input[] Inputs = Enum.GetValues<Input>();

    public static Graph<Input, Observed> Record(Lane lane, Input[]? alphabet = null, bool trace = true) =>
        Comparison.Record<State, Input, Observed>(new Session(lane).Capture(), alphabet ?? Inputs, Depth, (s, a) =>
        {
            var session = new Session(lane, s);
            var result = session.Execute(a);
            if (!trace && result is { } r) result = r with { Events = "" };
            return (session.Capture(), result);
        });

    public static string Path(Input[]? word) => word == null ? "-" : string.Join(" ", word);

    public static void Replay(Lane candidate, Input[] word)
    {
        var left = new Session(Lane.Sync);
        var right = new Session(candidate);
        foreach (var action in word)
        {
            var x = left.Execute(action);
            var y = right.Execute(action);
            string status = !x.HasValue || !y.HasValue ? "unavailable" : x == y ? "same" : "different";
            Console.WriteLine($"{action} [{status}]");
            Console.WriteLine($"  Sync: {x?.ToString() ?? "unavailable"}");
            Console.WriteLine($"  {candidate}: {y?.ToString() ?? "unavailable"}");
            if (!x.HasValue || !y.HasValue) break;
        }
        Console.WriteLine($"waits={left.Waits}/{right.Waits}");
    }
}
