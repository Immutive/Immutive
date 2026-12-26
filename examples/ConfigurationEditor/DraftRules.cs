using Immutive.StructuralView.Editing;

namespace ConfigurationEditor;

// One editor, one fixed pool. Rows can move or disappear, even when the total is unchanged.
internal static class DraftRules
{
    internal readonly record struct Inputs(int? Minimum, int? Capacity, int? Total, bool Japanese);

    public static IEnumerable<EditProblem> Validate(DraftStructureEditing.Fields0 fields, bool ja,
        Func<DraftStructureEditing.Fields1, Inputs, IEnumerable<EditProblem>>? checkPool = null)
    {
        var pool = fields.Pool;
        int? minimum = Read(pool.Minimum), capacity = Read(pool.Capacity);
        int? sum = 0;
        var rows = fields.Queues;
        foreach (int key in rows.Keys())
        {
            var row = rows.ByKey(key);
            var name = row.Name;
            if (!Settings.ValidName(name.Value))
                yield return name.Problem(ja ? "名前は 1～40 文字で、前後の空白や制御文字は使えません。" :
                    "Use 1–40 characters without outer spaces or control characters.");

            var slots = row.Slots;
            int? count = Read(slots);
            if (count is < 1 or > 64)
            {
                sum = null;
                yield return slots.Problem(ja ? $"枠数 {count} は範囲外です。1～64 にしてください。" : $"{count} is outside the range of 1 to 64 slots.");
                continue;
            }

            sum += count;
            if (capacity is >= 1 and <= 64 && count > capacity)
                yield return slots.Problem(ja ? $"このキューの {count} 枠だけで上限の {capacity} 枠を超えています。" :
                    $"This queue needs {count} slots, exceeding the capacity of {capacity} slots.");
        }

        var input = new Inputs(minimum, capacity, sum, ja);
        foreach (var problem in (checkPool ?? PoolProblems)(pool, input)) yield return problem;
    }

    // A conversion error keeps the last typed value. It cannot justify a dependent diagnostic.
    private static int? Read(EditField<int> field) => field.InvalidText is null ? field.Value : null;

    internal static IEnumerable<EditProblem> PoolProblems(DraftStructureEditing.Fields1 pool, Inputs input)
    {
        var (minimum, capacity, sum, ja) = input;
        // The factory takes ints. Ignore any rule whose input is unavailable.
        if (Budget.TryCreate(minimum.GetValueOrDefault(), capacity.GetValueOrDefault(), sum.GetValueOrDefault(),
            out _, out var issues)) yield break;
        foreach (var issue in issues)
        {
            switch (issue.Code, issue.Members[0])
            {
                case ("Order", _) when minimum is >= 1 and <= 64 && capacity is >= 1 and <= 64:
                    yield return pool.Minimum.Problem(ja ? $"最小稼働数 {minimum} が上限 {capacity} を超えています。" : $"Minimum {minimum} exceeds capacity {capacity}.");
                    break;
                case ("RangeAttribute", nameof(Budget.Minimum)) when minimum.HasValue:
                    yield return pool.Minimum.Problem(ja ? $"最小稼働数 {minimum} は範囲外です。1～64 にしてください。" : $"Minimum {minimum} must be between 1 and 64.");
                    break;
                case ("RangeAttribute", nameof(Budget.Capacity)) when capacity.HasValue:
                    yield return pool.Capacity.Problem(ja ? $"上限 {capacity} は範囲外です。1～64 にしてください。" : $"Capacity {capacity} must be between 1 and 64.");
                    break;
                case ("Total", _) when sum.HasValue && capacity is >= 1 and <= 64:
                    yield return pool.Capacity.Problem(sum > 64
                        ? ja ? $"上限 {capacity} 枠に対して合計 {sum} 枠です。合計を 64 枠以下に減らしてください。" :
                            $"Capacity is {capacity}. The queues require {sum} slots. Reduce the total to 64 or fewer."
                        : ja ? $"上限は {capacity} 枠です。{sum} 枠以上にしてください。" :
                            $"Capacity is {capacity}. The queues need at least {sum} slots.");
                    break;
            }
        }
    }
}
