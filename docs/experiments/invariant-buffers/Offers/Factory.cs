using FactorySimulator;

namespace Trial;

internal static class Workload
{
    internal static void Run()
    {
        var draft = Factory.Sample() with { Shifts = [new(1, 725, 1020)] };
        static Draft? Change(Draft d, int n)
        {
            var candidate = d with { Shifts = d.Shifts.SetItem(0, d.Shifts[0] with { Start = n }) };
            return Factory.Validate(candidate).Count == 0 ? candidate : null;
        }
        Compare.Nearest("factory", 700, 740, 725, n => Change(draft, n),
            d => d.Shifts[0].Start, 720, 10);
        var overlap = draft with { Breaks = [draft.Breaks[0], new(2, 1, 750, 790)] };
        Compare.Impossible(700, 740, n => Change(overlap, n));
        if (draft.Shifts[0].Start != 725) throw new InvalidOperationException();
    }
}
