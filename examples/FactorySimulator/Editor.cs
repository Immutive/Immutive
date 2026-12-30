using System.Collections.Immutable;
using System.Globalization;
using Immutive.StateMachines;
using Immutive.StructuralView;
using Immutive.StructuralView.Editing;

namespace FactorySimulator;

internal readonly record struct Cell(string Table, int Id, string Field);

// The session owns typed edits. Keep input spelling and checkpoints across partial commits,
// which replace the session baseline. A checkpoint covers all tabs, including a pending error.
internal sealed partial class Editor
{
    private sealed record State(Draft Working, Draft Committed, Draft Baseline, Draft Valid,
        ImmutableDictionary<Cell, string> Text, ImmutableHashSet<Cell> Invalid);
    private State state;
    private readonly StateMachine<Draft, (Draft Candidate, bool HasErrors)> commit;
    private DraftEditSession session;
    private readonly List<State> undo = [], redo = [];
    private int next;
    private readonly HashSet<int> allocated = [];
    public Draft Working => state.Working;
    public Draft Committed => state.Committed;
    public Draft Baseline => state.Baseline;
    public Draft Valid => state.Valid;
    public Result Preview { get; private set; }
    public bool Held => Problems.Count != 0;
    public bool Dirty => Pending.Count != 0;
    public long Revision { get; private set; }
    public bool CanUndo => undo.Count != 0;
    public bool CanRedo => redo.Count != 0;
    public IReadOnlyList<Problem> Problems { get; private set; } = [];
    public IReadOnlyList<Problem> Conflicts { get; private set; } = [];
    public StructureComparison Comparison => Draft.StructureSchema.Compare(Baseline, Valid);

    public Editor(Draft initial)
    {
        var model = Factory.Build(initial).Edit();
        commit = new(model, static (_, edit) => edit.HasErrors
            ? Decision<Draft>.Reject("invalid-edit")
            : Decision<Draft>.Accept(Factory.Build(edit.Candidate).Edit()));
        state = Clean(model, model);
        session = Draft.StructureSchema.BeginEdit(model);
        Preview = Factory.Calculate(model);
        Reserve(model);
    }

    private static State Clean(Draft d, Draft baseline) =>
        new(d, d, baseline, d, ImmutableDictionary<Cell, string>.Empty, ImmutableHashSet<Cell>.Empty);

    private void Reserve(Draft d) => allocated.UnionWith(d.Lines.Select(r => r.Id).Concat(d.Steps.Select(r => r.Id))
        .Concat(d.Machines.Select(r => r.Id)).Concat(d.Rates.Select(r => r.Id)).Concat(d.Products.Select(r => r.Id))
        .Concat(d.Shifts.Select(r => r.Id)).Concat(d.Breaks.Select(r => r.Id)));

    private void Restore(State value, bool rebuild = true)
    {
        state = value;
        pending = null;
        if (rebuild) session = Draft.StructureSchema.BeginEdit(Working);
        Problems = [.. state.Invalid.Select(c => new Problem(c.Table, c.Id, c.Field,
            "数値を入力してください。", "Enter a number.")), .. Factory.Validate(Working)];
        if (!Held) state = state with { Valid = Working };
        Preview = Factory.Calculate(Valid);
        Conflicts = [];
        Revision++;
    }

    private void Update(State value, bool rebuild = true)
    {
        undo.Add(state);
        if (undo.Count > 80) undo.RemoveAt(0);
        redo.Clear();
        Restore(value, rebuild);
    }

    private bool Transfer(List<State> from, List<State> to)
    {
        if (from.Count == 0) return false;
        to.Add(state);
        Restore(from[^1]);
        from.RemoveAt(from.Count - 1);
        return true;
    }
    public bool Undo() => Transfer(undo, redo);
    public bool Redo() => Transfer(redo, undo);
    public void Cancel() => Update(Clean(Committed, Baseline));
    public void Reset()
    {
        var sample = Factory.Sample();
        Reserve(sample);
        Update(Clean(sample, sample));
    }
    public void UseBaseline()
    {
        if (!Held) Update(state with { Baseline = Working });
    }
    public bool Load(string json, long expectedRevision)
    {
        if (expectedRevision != Revision || Dirty || Documents.Import(json) is not { } d) return false;
        Reserve(d);
        Update(Clean(d, Baseline));
        return true;
    }

    // Resolve the key on each operation. A removed row cannot redirect an old input to its neighbour.
    private static object? Field(DraftEditSession edit, Cell c)
    {
        var f = edit.Fields;
        int id = c.Id;
        return (c.Table, c.Field) switch
        {
            ("", "Price") when id == 0 => f.Price,
            ("Lines", "Name") => f.Lines.ByKey(id).Name,
            ("Lines", "Product") => f.Lines.ByKey(id).Product,
            ("Steps", "Name") => f.Steps.ByKey(id).Name,
            ("Machines", "Name") => f.Machines.ByKey(id).Name,
            ("Machines", "Uptime") => f.Machines.ByKey(id).Uptime,
            ("Machines", "Power") => f.Machines.ByKey(id).Power,
            ("Rates", "Product") => f.Rates.ByKey(id).Product,
            ("Rates", "Speed") => f.Rates.ByKey(id).Speed,
            ("Products", "Code") => f.Products.ByKey(id).Code,
            ("Products", "Name") => f.Products.ByKey(id).Name,
            ("Shifts", "Start") => f.Shifts.ByKey(id).Start,
            ("Shifts", "End") => f.Shifts.ByKey(id).End,
            ("Breaks", "Start") => f.Breaks.ByKey(id).Start,
            ("Breaks", "End") => f.Breaks.ByKey(id).End,
            _ => null
        };
    }

    private static bool Exists(Draft d, Cell c) => c.Table switch
    {
        "" => c.Id == 0,
        "Lines" => d.Lines.Any(r => r.Id == c.Id),
        "Steps" => d.Steps.Any(r => r.Id == c.Id),
        "Machines" => d.Machines.Any(r => r.Id == c.Id),
        "Rates" => d.Rates.Any(r => r.Id == c.Id),
        "Products" => d.Products.Any(r => r.Id == c.Id),
        "Shifts" => d.Shifts.Any(r => r.Id == c.Id),
        "Breaks" => d.Breaks.Any(r => r.Id == c.Id),
        _ => false
    };

    public string Read(Cell c) => state.Text.TryGetValue(c, out var raw) ? raw : Format(Field(session, c));
    private static string Format(object? field) => field switch
    {
        EditField<string> text => text.Value,
        EditField<decimal> number => number.Value.ToString("0.############################", CultureInfo.InvariantCulture),
        EditField<int> minute => minute.Value.ToString(CultureInfo.InvariantCulture),
        _ => ""
    };

    private static bool TryNumber(string text, out decimal value) =>
        decimal.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value);

    private static bool Write(DraftEditSession edit, Cell c, string text)
    {
        const NumberStyles signed = NumberStyles.AllowLeadingSign;
        switch (Field(edit, c))
        {
            case EditField<string> value: value.Set(text); return true;
            case EditField<int> value when int.TryParse(text, signed, CultureInfo.InvariantCulture, out int i):
                value.Set(i); return true;
            case EditField<decimal> value when TryNumber(text, out decimal d):
                value.Set(d); return true;
            default: return false;
        }
    }
    private static Draft Snapshot(DraftEditSession edit) =>
        edit.TryBuild(out var built, out var error) ? built : throw new InvalidOperationException("Cannot preview", error);

    public void Set(Cell c, string text)
    {
        if (!Exists(Working, c) || Field(session, c) is null || Read(c) == text) return;
        bool valid = Write(session, c, text);
        Update(state with { Working = valid ? Snapshot(session) : Working,
            Text = state.Text.SetItem(c, text), Invalid = valid ? state.Invalid.Remove(c) : state.Invalid.Add(c) }, false);
    }

    public void Rename(int productId, string code)
    {
        var row = Working.Products.SingleOrDefault(r => r.Id == productId);
        if (row == null || row.Code == code || Working.Products.Count(p => p.Code == row.Code) != 1) return;
        var touched = new List<Cell> { new("Products", row.Id, "Code") };
        touched.AddRange(Working.Lines.Where(l => l.Product == row.Code).Select(l => new Cell("Lines", l.Id, "Product")));
        touched.AddRange(Working.Rates.Where(r => r.Product == row.Code).Select(r => new Cell("Rates", r.Id, "Product")));
        session.Batch(_ => { foreach (var c in touched) Write(session, c, code); });
        Update(state with { Working = Snapshot(session), Text = state.Text.RemoveRange(touched) }, false);
    }

    // A parent operation covers descendants in either snapshot, including pending removals.
    private static bool Includes(Draft d, Cell root, Cell c)
    {
        if (root.Field != "") return root == c;
        if (root.Table == c.Table) return root.Id == c.Id;
        return Parent(d, c) is { } p && Includes(d, root, p);
    }
    private static Cell? Parent(Draft d, Cell c) => c.Table switch
    {
        "Rates" when d.Rates.SingleOrDefault(r => r.Id == c.Id) is { } r => new("Machines", r.MachineId, ""),
        "Machines" when d.Machines.SingleOrDefault(m => m.Id == c.Id) is { } m => new("Steps", m.StepId, ""),
        "Steps" when d.Steps.SingleOrDefault(s => s.Id == c.Id) is { } s => new("Lines", s.LineId, ""),
        "Breaks" when d.Breaks.SingleOrDefault(b => b.Id == c.Id) is { } b => new("Shifts", b.ShiftId, ""),
        _ => null
    };

    // Follow the same containment edges as Parent, from the root down. Keys are
    // unique within a table, not across tables. A product reference is not ownership.
    private static HashSet<Cell> Subtree(Draft d, Cell root)
    {
        var rows = new HashSet<Cell> { root };
        void Include(string parent, int parentId, string child, int id)
        {
            if (rows.Contains(new(parent, parentId, ""))) rows.Add(new(child, id, ""));
        }
        if (root.Table == "Lines")
            foreach (var s in d.Steps) Include("Lines", s.LineId, "Steps", s.Id);
        if (root.Table is "Lines" or "Steps")
            foreach (var m in d.Machines) Include("Steps", m.StepId, "Machines", m.Id);
        if (root.Table is "Lines" or "Steps" or "Machines")
            foreach (var r in d.Rates) Include("Machines", r.MachineId, "Rates", r.Id);
        if (root.Table == "Shifts")
            foreach (var b in d.Breaks) Include("Shifts", b.ShiftId, "Breaks", b.Id);
        return rows;
    }

    private static Draft Overlay(Draft before, Draft after, Cell root)
    {
        // A deleted child exists only in the original and an added one only in the draft.
        var previous = Subtree(before, root);
        var current = Subtree(after, root);
        ImmutableArray<T> Merge<T>(string table, ImmutableArray<T> original, ImmutableArray<T> edited, Func<T,int> key)
        {
            bool Selected(HashSet<Cell> scope, T r) => scope.Contains(new(table, key(r), ""));
            // A parent may reorder its own children while also removing or adding
            // some. Preserve that interleaving only when the other keys still match.
            if (table != root.Table)
            {
                var outside = original.Where(r => !Selected(previous, r)).ToArray();
                if (outside.Select(key).SequenceEqual(edited.Where(r => !Selected(current, r)).Select(key)))
                {
                    var saved = outside.ToDictionary(key);
                    return [.. edited.Select(r => saved.GetValueOrDefault(key(r), r))];
                }
            }
            // A step's position belongs to its line. Fill only the selected slots in
            // committed order, then append additions. Never infer a position from a
            // neighbouring row that might itself be pending deletion or movement.
            var selected = new Queue<T>(edited.Where(r => Selected(current, r)));
            var rows = ImmutableArray.CreateBuilder<T>();
            foreach (var row in original)
            {
                if (!Selected(previous, row)) rows.Add(row);
                else if (selected.TryDequeue(out var replacement)) rows.Add(replacement);
            }
            rows.AddRange(selected);
            return rows.ToImmutable();
        }
        return before with
        {
            Lines = Merge("Lines", before.Lines, after.Lines, x => x.Id),
            Steps = Merge("Steps", before.Steps, after.Steps, x => x.Id),
            Machines = Merge("Machines", before.Machines, after.Machines, x => x.Id),
            Rates = Merge("Rates", before.Rates, after.Rates, x => x.Id),
            Products = Merge("Products", before.Products, after.Products, x => x.Id),
            Shifts = Merge("Shifts", before.Shifts, after.Shifts, x => x.Id),
            Breaks = Merge("Breaks", before.Breaks, after.Breaks, x => x.Id)
        };
    }

    public bool Apply(Cell? scope = null)
    {
        if (scope is not { } root)
        {
            var full = commit.Step(Committed, (Working, Held));
            if (!full.Accepted) return false;
            Update(Clean(full.State, Baseline));
            return true;
        }
        bool Matches(Cell c) => Includes(Working, root, c) || Includes(Committed, root, c);
        if (state.Invalid.Any(Matches)) return false;
        Draft candidate;
        if (root.Field.Length != 0)
        {
            if (!Exists(Committed, root) || !Exists(Working, root)) return false;
            var single = Draft.StructureSchema.BeginEdit(Committed);
            if (!Write(single, root, Read(root))) return false;
            candidate = Snapshot(single);
        }
        else
        {
            if (!Exists(Working, root) && !Exists(Committed, root)) return false;
            candidate = Overlay(Committed, Working, root);
        }
        Conflicts = Factory.Validate(candidate);
        var selected = commit.Step(Committed, (candidate, Conflicts.Count != 0));
        if (!selected.Accepted) return false;
        Update(state with { Committed = selected.State, Text = state.Text.RemoveRange(state.Text.Keys.Where(Matches)) });
        return true;
    }

    private int Id()
    {
        while (!allocated.Add(++next)) { }
        return next;
    }
    public int Add(string table, int parentId = 0)
    {
        int id = Id();
        var d = Working;
        var code = d.Products.FirstOrDefault()?.Code ?? "A";
        switch (table)
        {
            case "Lines": d = d with { Lines = d.Lines.Add(new(id, $"L{id}", code)) }; break;
            case "Steps": d = d with { Steps = d.Steps.Add(new(id, parentId, $"S{id}")) }; break;
            case "Machines":
                var line = d.Steps.Single(s => s.Id == parentId).LineId;
                code = d.Lines.Single(l => l.Id == line).Product;
                d = d with { Machines = d.Machines.Add(new(id, parentId, $"M{id}", 100, 10)),
                    Rates = d.Rates.Add(new(Id(), id, code, 100)) };
                break;
            case "Rates":
                var used = d.Rates.Where(r => r.MachineId == parentId).Select(r => r.Product);
                code = d.Products.Select(p => p.Code).Except(used).FirstOrDefault() ?? "";
                d = d with { Rates = d.Rates.Add(new(id, parentId, code, 100)) };
                break;
            case "Products": d = d with { Products = d.Products.Add(new(id, $"P{id}", $"P{id}")) }; break;
            case "Shifts": d = d with { Shifts = d.Shifts.Add(new(id, 0, 60)) }; break;
            case "Breaks": d = d with { Breaks = d.Breaks.Add(new(id, parentId, 0, 15)) }; break;
            default: throw new ArgumentException(nameof(table));
        }
        Update(state with { Working = d });
        return id;
    }

    public void Remove(string table, int id)
    {
        Cell root = new(table, id, "");
        if (!Exists(Working, root) || table == "") return;
        var empty = new Draft(Working.Price, [], [], [], [], [], [], []);
        var d = Overlay(Working, empty, root);
        Update(state with { Working = d, Text = state.Text.RemoveRange(state.Text.Keys.Where(c => !Exists(d, c))),
            Invalid = state.Invalid.Except(state.Invalid.Where(c => !Exists(d, c))) });
    }

    public void MoveStep(int id, int delta)
    {
        var rows = Working.Steps;
        int at = Array.FindIndex(rows.ToArray(), r => r.Id == id);
        if (at < 0 || delta is not (-1 or 1)) return;
        int to = at + delta;
        while (to >= 0 && to < rows.Length && rows[to].LineId != rows[at].LineId) to += delta;
        if (to < 0 || to >= rows.Length) return;
        session.Batch(_ =>
        {
            session.Fields.Steps.Move(id, to);
            if (Math.Abs(to - at) > 1) session.Fields.Steps.Move(rows[to].Id, at);
        });
        Update(state with { Working = Snapshot(session) }, false);
    }
}
