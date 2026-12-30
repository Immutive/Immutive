namespace FactorySimulator;

internal static class Recovery
{
    internal static void Check()
    {
        var e = new Editor(Workload.Create(4, 2));
        var cell = new Cell("Rates", 1, "Speed");
        e.Set(cell, "+100.00");
        var old = e.Working;
        var before = e.Revision;
        int[] ids = [5, 1];
        bool Paste(string text) => e.Paste(ids, false, text, e.Revision);
        // Comparing the normalized typed value alone would turn this exact replay into an edit, losing redo.
        if (old.Rates[0].Speed.ToString("0") == e.Read(cell)) throw new Exception("Missing spelling counterexample");
        const string valid = "A\t94\nA\t'+100.00";
        if (Paste("A\t94\nA\t1e3") || Paste("A\t94\nP2\t100") ||
            e.Revision != before || !ReferenceEquals(old, e.Working) || !Paste(valid) ||
            e.Preview.Output != 194 * 480m || !e.Undo() || !ReferenceEquals(old, e.Working) ||
            e.Read(cell) != "+100.00" || !e.CanRedo || e.Paste(ids, false, valid, before) ||
            !Paste("A\t100\nA\t'+100.00") || !e.CanRedo || !e.Redo() ||
            e.Preview.Output != 194 * 480m || !e.Undo() || !Paste("A\t96\nA\t99") ||
            e.CanRedo || e.Preview.Output != 195 * 480m || old.Rates[4].Speed != 100)
            throw new Exception("Reject, retry, restore spelling, redo or fork failed");
    }
}
