using System.Collections.Immutable;
using System.Globalization;
using Immutive.StructuralView.Editing;
using Immutive.StructuralView.Inputs;

namespace FactorySimulator;

internal enum Route { Current, Shared, Hand }

internal sealed partial class Editor
{
    public static Route Method { get; set; }

    // Called after the app's revision, Held and null checks. Nothing escapes before validation.
    private bool BatchPaste(IReadOnlyList<int> ids, bool machines, string text)
    {
        if (ids is null || ids.Count == 0 || ids.Count > (machines ? Working.Machines.Length : Working.Rates.Length))
            return false;
        var keys = ids.ToArray();
        var input = new Dictionary<Cell, string>();
        Draft? candidate;
        if (Method == Route.Hand)
            candidate = Replace(keys, machines, text, input);
        else
        {
            var available = machines ? Working.Machines.Select(r => r.Id).ToHashSet()
                : Working.Rates.Select(r => r.Id).ToHashSet();
            if (keys.Any(id => !available.Remove(id))) return false;
            var proposed = Draft.StructureSchema.BeginEdit(Working);
            var equipment = proposed.Fields.Machines;
            var rates = proposed.Fields.Rates;
            static EditAccess Allow() => new(EditMode.Editable);
            EditCell Bind(Cell c, object field)
            {
                string Visible() => state.Text.TryGetValue(c, out var raw) ? raw : Format(field);
                string Remember(string value)
                {
                    if (value != Visible()) input[c] = value;
                    return value;
                }
                return field switch
                {
                    EditField<string> code => code.Bind(Allow, _ => Visible(), value => (true, Remember(value))),
                    EditField<decimal> n => n.Bind(Allow, _ => Visible(), value => (TryNumber(Remember(value), out var d), d)),
                    _ => throw new InvalidOperationException()
                };
            }
            EditCell[] Row(int key)
            {
                if (machines)
                {
                    var m = equipment.ByKey(key);
                    return [Bind(new("Machines", key, "Uptime"), m.Uptime), Bind(new("Machines", key, "Power"), m.Power)];
                }
                var r = rates.ByKey(key);
                return [Bind(new("Rates", key, "Product"), r.Product), Bind(new("Rates", key, "Speed"), r.Speed)];
            }
            if (proposed.Paste(new EditRange(keys.Select(Row)), text) != PasteResult.Applied) return false;
            if (input.Count == 0) return true;
            if (!proposed.TryBuild(out candidate, out _)) return false;
        }
        if (candidate == null) return false;
        if (input.Count == 0) return true;
        if (Factory.Validate(candidate).Count != 0) return false;
        Update(state with { Working = candidate, Text = state.Text.SetItems(input) });
        return true;
    }

    // Control for these two fixed, always-editable tables. Share the actual TSV grammar.
    private Draft? Replace(int[] keys, bool machines, string text, Dictionary<Cell, string> input)
    {
        var rows = ClipboardText.Decode(text, keys.Length, 2);
        if (rows == null || rows.Count != keys.Length || rows.Any(row => row.Count != 2)) return null;
        var positions = new Dictionary<int, int>(keys.Length);
        for (int i = 0; i < keys.Length; i++)
            if (!positions.TryAdd(keys[i], i)) return null;
        string Raw(Cell cell, string before, int row, int col, bool code = false)
        {
            string next = ClipboardText.Unescape(rows[row][col], code);
            if (state.Text.GetValueOrDefault(cell, before) != next) input[cell] = next;
            return next;
        }
        static string Number(decimal value) => value.ToString("0.############################", CultureInfo.InvariantCulture);
        if (machines)
        {
            var result = Working.Machines.ToBuilder();
            for (int j = 0; j < result.Count; j++)
            {
                var m = result[j];
                if (!positions.Remove(m.Id, out int i)) continue;
                if (!TryNumber(Raw(new("Machines", m.Id, "Uptime"), Number(m.Uptime), i, 0), out var uptime)
                    || !TryNumber(Raw(new("Machines", m.Id, "Power"), Number(m.Power), i, 1), out var power)) return null;
                if (uptime != m.Uptime || power != m.Power)
                    result[j] = m with { Uptime = uptime == m.Uptime ? m.Uptime : uptime, Power = power == m.Power ? m.Power : power };
            }
            using var measure = Meter.Time(Phase.Draft);
            return positions.Count != 0 ? null : Working with { Machines = result.MoveToImmutable() };
        }
        else
        {
            var result = Working.Rates.ToBuilder();
            for (int j = 0; j < result.Count; j++)
            {
                var r = result[j];
                if (!positions.Remove(r.Id, out int i)) continue;
                string code = Raw(new("Rates", r.Id, "Product"), r.Product, i, 0, true);
                if (!TryNumber(Raw(new("Rates", r.Id, "Speed"), Number(r.Speed), i, 1), out var speed)) return null;
                if (code != r.Product || speed != r.Speed)
                    result[j] = r with { Product = code, Speed = speed == r.Speed ? r.Speed : speed };
            }
            using var measure = Meter.Time(Phase.Draft);
            return positions.Count != 0 ? null : Working with { Rates = result.MoveToImmutable() };
        }
    }
}
