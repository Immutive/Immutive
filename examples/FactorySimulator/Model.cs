using System.Collections.Immutable;
using System.ComponentModel.DataAnnotations;
using Immutive.Immutability;
using Immutive.Invariants;
using Immutive.StructuralView;
using Immutive.ValueCollections;

namespace FactorySimulator;

// IDs identify rows throughout edits. Product codes and display names remain editable values.
[Immutable] public sealed record LineRow([property: StructureSchemaKey] int Id, string Name, string Product);
[Immutable] public sealed record StepRow([property: StructureSchemaKey] int Id, int LineId, string Name);
[Immutable] public sealed record MachineRow([property: StructureSchemaKey] int Id, int StepId, string Name, decimal Uptime, decimal Power);
[Immutable] public sealed record RateRow([property: StructureSchemaKey] int Id, int MachineId, string Product, decimal Speed);
[Immutable] public sealed record ProductRow([property: StructureSchemaKey] int Id, string Code, string Name);
[Immutable] public sealed record ShiftRow([property: StructureSchemaKey] int Id, int Start, int End);
[Immutable] public sealed record BreakRow([property: StructureSchemaKey] int Id, int ShiftId, int Start, int End);

[Immutable, GenerateStructureSchema("factory"), GenerateStructureEdits]
public sealed record Draft(decimal Price, ImmutableArray<LineRow> Lines, ImmutableArray<StepRow> Steps,
    ImmutableArray<MachineRow> Machines, ImmutableArray<RateRow> Rates, ImmutableArray<ProductRow> Products,
    ImmutableArray<ShiftRow> Shifts, ImmutableArray<BreakRow> Breaks);

public sealed record Problem(string Table, int Id, string Field, string Ja, string En);

// Parent constraints produce a checked calendar value; individual break containment is checked below.
[Immutable, GenerateInvariantFactory]
public sealed partial record OperatingWindow
{
    [Range(0, 1440)] public int Start { get; }
    [Range(0, 1440)] public int End { get; }
    [Range(0, 1440)] public int BreakMinutes { get; }

    [Invariant(nameof(Start), nameof(End), Code = "ShiftOrder")]
    private static bool Ordered(int start, int end) => start < end;

    [Invariant(nameof(Start), nameof(End), nameof(BreakMinutes), Code = "BreakTotal")]
    private static bool Fits(int start, int end, int breakMinutes) => breakMinutes <= end - start;
}

[Immutable] public sealed record FactoryMachine(MachineRow Machine, ValueDictionary<string, RateRow> Rates);
[Immutable] public sealed record FactoryStep(StepRow Step, ValueArray<FactoryMachine> Machines);
[Immutable] public sealed record FactoryLine(LineRow Line, ValueArray<FactoryStep> Steps);
[Immutable] public sealed record FactoryShift(ShiftRow Shift, OperatingWindow Window, ValueArray<BreakRow> Breaks);

[Immutable]
public sealed partial record Factory
{
    public const int MaxId = 1_000_000_000;
    public decimal Price { get; }
    public ValueArray<FactoryLine> Lines { get; }
    public ValueDictionary<string, ProductRow> Products { get; }
    public ValueArray<FactoryShift> Shifts { get; }
    // Global interleaving is independent of nesting. Keep only order metadata, not a second draft.
    private readonly ValueArray<int> stepOrder, machineOrder, rateOrder, productOrder, breakOrder;

    private Factory(Draft draft, ILookup<int, RateRow>? rates)
    {
        Price = draft.Price;
        Products = new(draft.Products.Select(p => KeyValuePair.Create(p.Code, p)), StringComparer.Ordinal);
        FactoryMachine Machine(MachineRow machine) => new(machine,
            new((rates?[machine.Id] ?? draft.Rates.Where(rate => rate.MachineId == machine.Id))
                .Select(rate => KeyValuePair.Create(rate.Product, rate)), StringComparer.Ordinal));
        FactoryStep Step(StepRow step) => new(step, new(draft.Machines.Where(machine => machine.StepId == step.Id).Select(Machine)));
        Lines = new(draft.Lines.Select(line => new FactoryLine(line, new(draft.Steps.Where(step => step.LineId == line.Id).Select(Step)))));
        Shifts = new(draft.Shifts.Select(shift =>
        {
            var breaks = draft.Breaks.Where(row => row.ShiftId == shift.Id).ToArray();
            OperatingWindow.TryCreate(shift.Start, shift.End, breaks.Sum(row => row.End - row.Start), out var window, out _);
            return new FactoryShift(shift, window!, new(breaks));
        }));
        stepOrder = new(draft.Steps.Select(row => row.Id));
        machineOrder = new(draft.Machines.Select(row => row.Id));
        rateOrder = new(draft.Rates.Select(row => row.Id));
        productOrder = new(draft.Products.Select(row => row.Id));
        breakOrder = new(draft.Breaks.Select(row => row.Id));
    }

    public static Draft Sample() => new(30m,
        [new(1, "Line 1", "A")], [new(1, 1, "Filling"), new(2, 1, "Packaging")],
        [new(1, 1, "Filler", 100m, 10m), new(2, 2, "Packer", 100m, 5m)],
        [new(1, 1, "A", 100m), new(2, 2, "A", 110m)], [new(1, "A", "Citrus")],
        [new(1, 480, 1020)], [new(1, 1, 720, 780)]);

    public static Factory Build(Draft draft)
    {
        var problems = Validate(draft, out var rates);
        if (problems.Count != 0) throw new ArgumentException("Invalid factory settings: " + problems[0].En, nameof(draft));
        return new(draft, rates);
    }

    public Draft Edit()
    {
        var steps = Lines.SelectMany(line => line.Steps).ToArray();
        var machines = steps.SelectMany(step => step.Machines).ToArray();
        return new(Price, [.. Lines.Select(line => line.Line)],
            InOrder(steps.Select(step => step.Step), stepOrder, row => row.Id),
            InOrder(machines.Select(machine => machine.Machine), machineOrder, row => row.Id),
            InOrder(machines.SelectMany(machine => machine.Rates.Values), rateOrder, row => row.Id),
            InOrder(Products.Values, productOrder, row => row.Id), [.. Shifts.Select(shift => shift.Shift)],
            InOrder(Shifts.SelectMany(shift => shift.Breaks), breakOrder, row => row.Id));
    }

    private static ImmutableArray<T> InOrder<T>(IEnumerable<T> rows, ValueArray<int> order, Func<T, int> id)
    {
        var map = rows.ToDictionary(id);
        return [.. order.Select(key => map[key])];
    }

    public static IReadOnlyList<Problem> Validate(Draft draft) => Validate(draft, out _);

    private static IReadOnlyList<Problem> Validate(Draft draft, out ILookup<int, RateRow>? rates)
    {
        rates = null;
        var problems = new List<Problem>();
        void Add(string table, int id, string field, string ja, string en) => problems.Add(new(table, id, field, ja, en));
        if (draft is null) return [new("", 0, "", "設定が必要です。", "Supply factory settings.")];
        bool Shape<T>(ImmutableArray<T> rows, string table, int maximum, bool required) where T : class
        {
            if (!rows.IsDefault && rows.Length <= maximum && (!required || rows.Length > 0) && rows.All(row => row is not null)) return true;
            Add(table, 0, "", $"{(required ? 1 : 0)}～{maximum}件の行が必要です。", $"Supply { (required ? 1 : 0) } to {maximum} non-null rows.");
            return false;
        }
        bool shape = Shape(draft.Lines, nameof(Draft.Lines), 64, true);
        shape &= Shape(draft.Steps, nameof(Draft.Steps), 256, true);
        shape &= Shape(draft.Machines, nameof(Draft.Machines), 1024, true);
        shape &= Shape(draft.Rates, nameof(Draft.Rates), 4096, true);
        shape &= Shape(draft.Products, nameof(Draft.Products), 128, true);
        shape &= Shape(draft.Shifts, nameof(Draft.Shifts), 32, true);
        shape &= Shape(draft.Breaks, nameof(Draft.Breaks), 256, false);
        if (!shape) return problems;

        bool Ids<T>(ImmutableArray<T> rows, string table, Func<T, int> id)
        {
            var used = new HashSet<int>();
            bool valid = true;
            foreach (var row in rows)
                if (id(row) is < 1 or > MaxId || !used.Add(id(row)))
                {
                    Add(table, 0, "", "行IDは表ごとに重複しない1～1,000,000,000の整数にしてください。",
                        "Use unique row IDs from 1 to 1,000,000,000 within each table.");
                    valid = false;
                }
            return valid;
        }
        bool ids = Ids(draft.Lines, nameof(Draft.Lines), row => row.Id);
        ids &= Ids(draft.Steps, nameof(Draft.Steps), row => row.Id);
        ids &= Ids(draft.Machines, nameof(Draft.Machines), row => row.Id);
        ids &= Ids(draft.Rates, nameof(Draft.Rates), row => row.Id);
        ids &= Ids(draft.Products, nameof(Draft.Products), row => row.Id);
        ids &= Ids(draft.Shifts, nameof(Draft.Shifts), row => row.Id);
        ids &= Ids(draft.Breaks, nameof(Draft.Breaks), row => row.Id);
        if (!ids) return problems; // Duplicate IDs cannot identify unique editor targets.

        void Text(string? value, string table, int id, string field, int length)
        {
            if (!ValidText(value, length)) Add(table, id, field,
                $"1～{length}文字で入力し、前後の空白・制御文字を除いてください。",
                $"Use 1–{length} characters without outer spaces or control characters.");
        }
        void Number(decimal value, decimal maximum, bool positive, string table, int id, string field)
        {
            if ((positive ? value <= 0 : value < 0) || value > maximum || decimal.Round(value, 4) != value)
                Add(table, id, field, $"{(positive ? "0より大きく" : "0以上")}{maximum}以下、小数4桁以内にしてください。",
                    $"Use {(positive ? "a positive value" : "zero or more")} up to {maximum}, with at most four decimal places.");
        }
        Number(draft.Price, 1_000_000m, false, "", 0, nameof(Draft.Price));
        var lines = draft.Lines.ToDictionary(row => row.Id);
        var steps = draft.Steps.ToDictionary(row => row.Id);
        var machines = draft.Machines.ToDictionary(row => row.Id);
        var shifts = draft.Shifts.ToDictionary(row => row.Id);
        var products = new HashSet<string>(StringComparer.Ordinal);
        Dictionary<string, IGrouping<string, ProductRow>>? duplicateProducts = null;
        foreach (var row in draft.Products)
        {
            Text(row.Code, nameof(Draft.Products), row.Id, nameof(ProductRow.Code), 24);
            Text(row.Name, nameof(Draft.Products), row.Id, nameof(ProductRow.Name), 80);
            if (row.Code is not null && !products.Add(row.Code))
            {
                duplicateProducts ??= DuplicateGroups(draft.Products, item => item.Code);
                if (duplicateProducts.Remove(row.Code, out var group))
                    foreach (var duplicate in group)
                        Add(nameof(Draft.Products), duplicate.Id, nameof(ProductRow.Code), "製品コードが重複しています。", "Product codes must be unique (case-sensitive).");
            }
        }
        foreach (var row in draft.Lines)
        {
            Text(row.Name, nameof(Draft.Lines), row.Id, nameof(LineRow.Name), 80);
            if (row.Product is null || !products.Contains(row.Product))
                Add(nameof(Draft.Lines), row.Id, nameof(LineRow.Product), "登録済みの製品コードを選んでください。", "Select a registered product code.");
            if (!draft.Steps.Any(step => step.LineId == row.Id))
                Add(nameof(Draft.Lines), row.Id, "", "ラインには1工程以上が必要です。", "Each line needs at least one step.");
        }
        foreach (var row in draft.Steps)
        {
            Text(row.Name, nameof(Draft.Steps), row.Id, nameof(StepRow.Name), 80);
            if (!lines.ContainsKey(row.LineId))
                Add(nameof(Draft.Steps), row.Id, nameof(StepRow.LineId), "存在するラインを指定してください。", "Select an existing line.");
            if (!draft.Machines.Any(machine => machine.StepId == row.Id))
                Add(nameof(Draft.Steps), row.Id, "", "工程には1設備以上が必要です。", "Each step needs at least one machine.");
        }
        // Large factories otherwise scan the entire rate table once per machine.
        // Preserve duplicate rows and input order. Only this Build can reuse the lookup.
        if (draft.Machines.Length >= 128)
            rates = draft.Rates.ToLookup(rate => rate.MachineId);
        foreach (var row in draft.Machines)
        {
            Text(row.Name, nameof(Draft.Machines), row.Id, nameof(MachineRow.Name), 80);
            Number(row.Uptime, 100m, false, nameof(Draft.Machines), row.Id, nameof(MachineRow.Uptime));
            Number(row.Power, 1_000_000m, false, nameof(Draft.Machines), row.Id, nameof(MachineRow.Power));
            if (!steps.TryGetValue(row.StepId, out var step))
                Add(nameof(Draft.Machines), row.Id, nameof(MachineRow.StepId), "存在する工程を指定してください。", "Select an existing step.");
            else if (lines.TryGetValue(step.LineId, out var line) &&
                !(rates is null ? draft.Rates.Any(rate => rate.MachineId == row.Id && rate.Product == line.Product)
                                : rates[row.Id].Any(rate => rate.Product == line.Product)))
            {
                Add(nameof(Draft.Machines), row.Id, "", "ラインの製品に対応する速度を登録してください。", "Supply a speed for this line's selected product.");
                Add(nameof(Draft.Lines), line.Id, nameof(LineRow.Product), "全設備に対応する速度がある製品を選んでください。", "Every machine on the line needs a rate for the selected product.");
            }
        }
        var combinations = new HashSet<(int, string)>();
        Dictionary<(int, string), IGrouping<(int, string), RateRow>>? duplicateRates = null;
        foreach (var row in draft.Rates)
        {
            Number(row.Speed, 1_000_000m, true, nameof(Draft.Rates), row.Id, nameof(RateRow.Speed));
            if (!machines.ContainsKey(row.MachineId))
                Add(nameof(Draft.Rates), row.Id, nameof(RateRow.MachineId), "存在する設備を指定してください。", "Select an existing machine.");
            if (row.Product is null || !products.Contains(row.Product))
                Add(nameof(Draft.Rates), row.Id, nameof(RateRow.Product), "登録済みの製品コードを選んでください。", "Select a registered product code.");
            else if (!combinations.Add((row.MachineId, row.Product)))
            {
                duplicateRates ??= DuplicateGroups(draft.Rates, item => (item.MachineId, item.Product));
                if (duplicateRates.Remove((row.MachineId, row.Product), out var group))
                    foreach (var duplicate in group)
                        Add(nameof(Draft.Rates), duplicate.Id, nameof(RateRow.Product), "同じ設備・製品の速度が重複しています。", "Each machine/product pair must have exactly one rate.");
            }
        }
        foreach (var row in draft.Shifts)
        {
            int total = draft.Breaks.Where(item => item.ShiftId == row.Id && item.Start is >= 0 and <= 1440 && item.End >= item.Start && item.End <= 1440)
                .Sum(item => item.End - item.Start);
            if (!OperatingWindow.TryCreate(row.Start, row.End, total, out _, out var violations))
                foreach (var violation in violations)
                {
                    // The individual boundaries below give precise repair targets when a break
                    // exceeds its shift. The total alone cannot tell which end is wrong.
                    if (violation.Members.Contains(nameof(OperatingWindow.BreakMinutes)) &&
                        draft.Breaks.Any(item => item.ShiftId == row.Id &&
                            (item.Start < row.Start || item.End > row.End)))
                        continue;
                    Add(nameof(Draft.Shifts), row.Id, violation.Members[0] == nameof(OperatingWindow.Start) ? nameof(ShiftRow.Start) : nameof(ShiftRow.End),
                        "0～1440分で開始＜終了とし、休憩合計をシフト内に収めてください。", "Use 0–1440 minutes, start before end, and breaks no longer than the shift.");
                }
        }
        foreach (var row in draft.Breaks)
        {
            if (!shifts.TryGetValue(row.ShiftId, out var shift))
                Add(nameof(Draft.Breaks), row.Id, nameof(BreakRow.ShiftId), "存在するシフトを指定してください。", "Select an existing shift.");
            else
            {
                if (row.Start < shift.Start)
                {
                    Add(nameof(Draft.Breaks), row.Id, nameof(BreakRow.Start), "休憩の開始がシフト開始より前です。", "The break starts before the shift.");
                    Add(nameof(Draft.Shifts), shift.Id, nameof(ShiftRow.Start), "休憩がこのシフトの開始より前に始まります。", "A break starts before this shift.");
                }
                if (row.End > shift.End)
                {
                    Add(nameof(Draft.Breaks), row.Id, nameof(BreakRow.End), "休憩の終了がシフト終了より後です。", "The break ends after the shift.");
                    Add(nameof(Draft.Shifts), shift.Id, nameof(ShiftRow.End), "休憩がこのシフトの終了より後に終わります。", "A break ends after this shift.");
                }
            }
            if (row.Start < 0)
                Add(nameof(Draft.Breaks), row.Id, nameof(BreakRow.Start), "休憩の開始は0分以上にしてください。", "Start the break at or after minute 0.");
            if (row.End > 1440 || row.Start >= row.End)
                Add(nameof(Draft.Breaks), row.Id, nameof(BreakRow.End), "0～1440分で開始＜終了にしてください。", "Use 0–1440 minutes with start before end.");
        }
        var orderedShifts = draft.Shifts.OrderBy(row => row.Start).ToArray();
        for (int i = 0; i < orderedShifts.Length; i++)
            for (int j = i + 1; j < orderedShifts.Length && orderedShifts[j].Start < orderedShifts[i].End; j++)
            {
                Add(nameof(Draft.Shifts), orderedShifts[i].Id, nameof(ShiftRow.End), "シフトが重複しています。", "Shifts must not overlap.");
                Add(nameof(Draft.Shifts), orderedShifts[j].Id, nameof(ShiftRow.Start), "シフトが重複しています。", "Shifts must not overlap.");
            }
        foreach (var group in draft.Breaks.GroupBy(row => row.ShiftId))
        {
            var ordered = group.OrderBy(row => row.Start).ToArray();
            for (int i = 0; i < ordered.Length; i++)
                for (int j = i + 1; j < ordered.Length && ordered[j].Start < ordered[i].End; j++)
                {
                    Add(nameof(Draft.Breaks), ordered[i].Id, nameof(BreakRow.End), "休憩が重複しています。", "Breaks must not overlap.");
                    Add(nameof(Draft.Breaks), ordered[j].Id, nameof(BreakRow.Start), "休憩が重複しています。", "Breaks must not overlap.");
                }
        }
        return problems.Distinct().ToArray();
    }

    // Build only on the first repeat. Consume each group at its second row so diagnostic
    // order still follows the original validation loop, even with interleaved errors.
    private static Dictionary<TKey, IGrouping<TKey, TRow>> DuplicateGroups<TRow, TKey>(
        ImmutableArray<TRow> rows, Func<TRow, TKey> key) where TKey : notnull =>
        rows.GroupBy(key).Where(group => group.Key is not null && group.Count() > 1)
            .ToDictionary(group => group.Key);

    private static bool ValidText(string? text, int maximum)
    {
        if (string.IsNullOrEmpty(text) || text.Length > maximum || char.IsWhiteSpace(text[0]) || char.IsWhiteSpace(text[^1])) return false;
        for (int i = 0; i < text.Length; i++)
        {
            if (char.IsControl(text[i])) return false;
            if (!char.IsSurrogate(text[i])) continue;
            if (!char.IsSurrogatePair(text, i)) return false;
            i++;
        }
        return true;
    }
}
