using System.Globalization;
using Immutive.StructuralView;

namespace FactorySimulator;

internal sealed record PendingChange(string Kind, string Before, string After);

internal sealed partial class Editor
{
    private Dictionary<Cell, PendingChange>? pending;
    private readonly HashSet<Cell> affected = [];
    public IReadOnlyDictionary<Cell, PendingChange> Pending => pending ??= CollectChanges();

    public bool Touched(string table, int id) =>
        Pending.Count != 0 && affected.Contains(new(table, id, ""));

    public void RestoreField(Cell c)
    {
        if (c.Field != "" && Pending.TryGetValue(c, out var change) && Exists(Committed, c))
            Set(c, change.Before);
    }

    // The report compares the chosen baseline with the last valid preview. The editor
    // compares the applied settings with the live draft, even during a validation error.
    private Dictionary<Cell, PendingChange> CollectChanges()
    {
        affected.Clear();
        var result = new Dictionary<Cell, PendingChange>();
        static string Describe(StructureNode? node) => node is null ? "—" :
            string.Join(" · ", node.EnumerateScalars().Select(n => Convert.ToString(n.Value, CultureInfo.InvariantCulture)));
        var changes = ReferenceEquals(Committed, Working) ? [] : Draft.StructureSchema.Compare(Committed, Working).Changes;
        foreach (var change in changes)
        {
            var path = change.Path.ToArray();
            string table = path[0].MemberId!;
            if (change.Kind == StructureChangeKind.Reordered)
            {
                var old = change.BeforeOrder.Select((key, i) => ((int)key!, i)).ToDictionary();
                for (int i = 0; i < change.AfterOrder.Count; i++)
                {
                    int key = (int)change.AfterOrder[i]!;
                    if (old[key] != i)
                        result[new(table, key, "")] = new("Reordered", $"#{old[key] + 1}", $"#{i + 1}");
                }
                continue;
            }
            Cell cell = path.Length == 1 ? new("", 0, table) :
                new(table, (int)path[1].Key!, path.Length == 2 ? "" : path[2].MemberId!);
            result[cell] = new(change.Kind.ToString(), Describe(change.Before),
                cell.Field == "" ? Describe(change.After) : Read(cell));
        }
        if (state.Invalid.Count != 0)
        {
            var applied = Draft.StructureSchema.BeginEdit(Committed);
            foreach (var cell in state.Invalid)
                result[cell] = new("Input", Exists(Committed, cell) ? Format(Field(applied, cell)) : "—", Read(cell));
        }
        foreach (var cell in result.Keys)
        {
            var model = Exists(Working, cell) ? Working : Committed;
            for (Cell? row = cell with { Field = "" }; row is { } c && affected.Add(c); row = Parent(model, c)) { }
        }
        return result;
    }
}
