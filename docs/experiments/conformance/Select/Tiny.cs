// The saved flag is observable only at lookup. No explicit transition table.
internal enum Command { Save, Lookup }

internal sealed class Ticket
{
    bool pending;

    public bool? Step(Command action)
    {
        if (action == Command.Save) { pending = true; return true; }
        bool found = pending;
        pending = false;
        return found;
    }
}

internal static class Tiny
{
    public static void Check()
    {
        var t = new Traces<Command, bool>(3, () => new Ticket().Step);
        var planner = new Planner<Command, bool>(t);
        var suite = planner.Local();
        int best = int.MaxValue, subsets = 1 << t.All.Length;
        for (int i = 0; i < subsets; i++)
        {
            string[] sample = t.All.Where((_, j) => (i & (1 << j)) != 0).ToArray();
            int steps = sample.Sum(w => w.Length);
            if (steps < best && !planner.Missing(sample).Any()) best = steps;
        }
        if (planner.Missing(suite).Any() || best != suite.Sum(w => w.Length))
            throw new InvalidOperationException("Tiny optimum disagrees.");
        Console.WriteLine($"tiny subsets={subsets} best={best} suite={string.Join(' ', suite)}");
    }
}
