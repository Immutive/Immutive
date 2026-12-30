namespace FactorySimulator;

internal sealed partial class Editor
{
    internal static bool Fast;
    internal static int Wrong;
    static HashSet<Cell> Descendants(Draft d, Cell root)
    {
        var chosen = new HashSet<Cell> { root };
        void Include(string parent, int parentId, string child, int id)
        {
            if (chosen.Contains(new(parent, parentId, ""))) chosen.Add(new(child, id, ""));
        }
        if (root.Table == "Lines")
            foreach (var s in d.Steps) Include("Lines", s.LineId, "Steps", s.Id);
        if (root.Table is "Lines" or "Steps")
            foreach (var m in d.Machines) Include("Steps", m.StepId, "Machines", m.Id);
        if (root.Table is "Lines" or "Steps" or "Machines")
            foreach (var r in d.Rates) Include("Machines", r.MachineId, "Rates", r.Id);
        if (root.Table == "Shifts")
            foreach (var b in d.Breaks) Include("Shifts", b.ShiftId, "Breaks", b.Id);
        return chosen;
    }
}
