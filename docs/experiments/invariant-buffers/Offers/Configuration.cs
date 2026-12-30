using ConfigurationEditor;

namespace Trial;

internal static class Workload
{
    internal static void Run()
    {
        var draft = new Draft(new(1, 64), [new(41, "A", 33), new(7, "B", 32)]);
        static Settings? Change(Draft d, int n) =>
            Settings.Accept(d with { Queues = d.Queues.SetItem(0, d.Queues[0] with { Slots = n }) });

        Compare.Nearest("configuration", 1, 64, 33, n => Change(draft, n),
            s => s.Queues[0].Slots, 32, 2);
        // A duplicate key cannot be fixed by changing slots.
        var duplicate = draft with { Queues = [draft.Queues[0], draft.Queues[1] with { Id = 41 }] };
        Compare.Impossible(1, 64, n => Change(duplicate, n));
        if (draft.Queues[0].Slots != 33) throw new InvalidOperationException();
    }
}
