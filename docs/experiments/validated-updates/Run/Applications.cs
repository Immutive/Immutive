using System.Collections.Immutable;
using ConfigurationEditor;
using BusinessDataManagement;
using Immutive.StructuralView.Editing;
using SettingsDraft = ConfigurationEditor.Draft;
using OrderDraft = BusinessDataManagement.Draft;
using QueueEdit = P4a.Edit<ConfigurationEditor.QueueRule>;
using LineEdit = P4a.Edit<BusinessDataManagement.Line>;

namespace P4a;

internal enum Mode { A, B, C, D, Interactive }
internal readonly struct QueueShape : IRow<QueueRule>
{
    public static int Key(QueueRule row) => row.Id;
    public static QueueRule Set(QueueRule row, int value) => row.Slots == value ? row : row with { Slots = value };
}
internal readonly struct LineShape : IRow<Line>
{
    public static int Key(Line row) => row.Id;
    public static Line Set(Line row, int value) => row.Quantity == value ? row : row with { Quantity = value };
}

// Only the harness separates staging from acceptance for timing. No staging callback
// gets a Settings or an intermediate Book and no operation retains a mutable editor.
internal static class Applications
{
    private static SettingsDraft Edit(Mode mode, SettingsDraft input, int? capacity, QueueEdit[] edits)
    {
        var session = SettingsDraft.StructureSchema.BeginEdit(input, validation: mode == Mode.Interactive);
        if (mode == Mode.Interactive)
        {
            session.EnableHistory(20);
            session.ValidateWith(SettingsChecks.Validate);
        }
        session.Batch(fields =>
        {
            if (capacity.HasValue) fields.Pool.Capacity.Set(capacity.Value);
            var queues = fields.Queues;
            HashSet<int>? retired = null;
            foreach (var op in edits)
                switch (op.Kind)
                {
                    case Kind.Set: queues.ByKey(op.Key).Slots.Set(op.Value); break;
                    case Kind.Add:
                        if (retired?.Contains(op.Item!.Id) == true) throw new ArgumentException("Reserved row key");
                        queues.Add(op.Item!);
                        break;
                    case Kind.Remove:
                        queues.Remove(op.Key);
                        (retired ??= []).Add(op.Key);
                        break;
                    case Kind.Move: queues.Move(op.Key, op.Value); break;
                    default: throw new ArgumentException();
                }
        });
        if (mode == Mode.Interactive) _ = session.Problems.Count;
        return session.TryBuild(out var result, out var error) ? result : throw error!;
    }

    internal static SettingsDraft Stage(Mode mode, SettingsDraft input, int? capacity, QueueEdit[] edits)
    {
        if (mode is Mode.D or Mode.Interactive) return Edit(mode, input, capacity, edits);

        var pool = capacity is int limit && limit != input.Pool.Capacity
            ? input.Pool with { Capacity = limit } : input.Pool;
        if (edits.Length == 0 && pool == input.Pool) return input;
        if (mode != Mode.C)
            return new(pool, Rows<QueueRule, QueueShape>.Apply(input.Queues, edits));

        // C. Bounded to 32 rows. Resolve IDs against the current order, with a single buffer.
        if (edits.Length == 0) return input with { Pool = pool };
        var rows = input.Queues.ToBuilder();
        HashSet<int>? removed = null;
        foreach (var op in edits)
        {
            int id = op.Kind == Kind.Add ? op.Item!.Id : op.Key;
            int i = 0;
            while (i < rows.Count && rows[i].Id != id) i++;
            if ((i < rows.Count) == (op.Kind == Kind.Add)) throw new ArgumentException("Row key");
            switch (op.Kind)
            {
                case Kind.Set:
                    if (rows[i].Slots != op.Value) rows[i] = rows[i] with { Slots = op.Value };
                    break;
                case Kind.Add:
                    if (removed?.Contains(id) == true) throw new ArgumentException("Reserved row key");
                    rows.Add(op.Item!);
                    break;
                case Kind.Remove:
                    (removed ??= []).Add(id);
                    rows.RemoveAt(i);
                    break;
                case Kind.Move:
                    var row = rows[i];
                    rows.RemoveAt(i);
                    rows.Insert(op.Value, row);
                    break;
                default: throw new ArgumentException();
            }
        }
        return new(pool, rows.DrainToImmutable());
    }

    private static OrderDraft Edit(Mode mode, OrderDraft input, LineEdit[] edits)
    {
        var session = OrderDraft.StructureSchema.BeginEdit(input, validation: false);
        session.Batch(fields =>
        {
            foreach (var op in edits)
            {
                if (op.Kind != Kind.Set) throw new ArgumentException();
                fields.Lines.ByKey(op.Key).Quantity.Set(op.Value);
            }
        });
        return session.TryBuild(out var result, out var error) ? result : throw error!;
    }

    internal static OrderDraft Stage(Mode mode, OrderDraft input, LineEdit[] edits)
    {
        if (mode == Mode.D) return Edit(mode, input, edits);
        if (edits.Length == 0) return input;
        if (mode != Mode.C) return input with { Lines = Rows<Line, LineShape>.Apply(input.Lines, edits) };

        var lines = input.Lines.ToBuilder();
        foreach (var op in edits)
        {
            if (op.Kind != Kind.Set) throw new ArgumentException();
            int i = 0;
            while (i < lines.Count && lines[i].Id != op.Key) i++;
            if (i == lines.Count) throw new ArgumentException("Line key");
            if (lines[i].Quantity != op.Value) lines[i] = lines[i] with { Quantity = op.Value };
        }
        return input with { Lines = lines.DrainToImmutable() };
    }

    internal static Settings? Update(Mode mode, Settings original, int? capacity, QueueEdit[] edits,
        out string? error, CancellationToken cancel = default)
    {
        cancel.ThrowIfCancellationRequested();
        var draft = Stage(mode, original.Edit(), capacity, edits);
        var accepted = Commit(mode, original, draft, out error);
        cancel.ThrowIfCancellationRequested();
        return accepted;
    }

    internal static Book? Update(Mode mode, Book original, Catalog catalog, LineEdit[] edits, out string? error,
        CancellationToken cancel = default)
    {
        cancel.ThrowIfCancellationRequested();
        var draft = Stage(mode, original.Orders[1].Edit(), edits);
        var accepted = Commit(mode, original, catalog, draft, out error);
        cancel.ThrowIfCancellationRequested();
        return accepted;
    }

    internal static Settings? Commit(Mode mode, Settings original, SettingsDraft draft, out string? error) =>
        mode == Mode.B ? SettingsUpdate.From(original, draft).Commit(out error) : Accept(draft, out error);

    internal static Book? Commit(Mode mode, Book original, Catalog catalog, OrderDraft draft, out string? error) =>
        mode == Mode.B ? OrderUpdate.From(original, catalog, draft).Commit(out error)
                       : Replace(original, catalog, draft, out error);

    internal static Book? Replace(Book original, Catalog catalog, OrderDraft draft, out string? error)
    {
        error = original.Without(1).Add(catalog, 1, draft, out var next);
        return error == null ? next : null;
    }

    internal static Settings? Accept(SettingsDraft draft, out string? error)
    {
        var result = Settings.Accept(draft);
        error = result == null ? Explain(draft) : null;
        return result;
    }

    // Accept returns null without a path. Refine failures only, never authorize a write here.
    private static string Explain(SettingsDraft draft)
    {
        if (draft.Pool == null) return "Pool";
        if (draft.Queues.IsDefaultOrEmpty || draft.Queues.Length > Settings.MaxRows) return "Queues";
        var keys = new HashSet<int>();
        int sum = 0;
        foreach (var row in draft.Queues)
        {
            if (row == null || row.Id < 1 || !keys.Add(row.Id)) return "Queues.Id";
            if (!Settings.ValidName(row.Name)) return $"Queues[{row.Id}].Name";
            if (row.Slots is < 1 or > 64) return $"Queues[{row.Id}].Slots";
            sum += row.Slots;
        }
        Budget.TryCreate(draft.Pool.Minimum, draft.Pool.Capacity, sum, out _, out var issues);
        return "Pool." + issues[0].Code + "(" + string.Join(",", issues[0].Members) + ")";
    }
}
