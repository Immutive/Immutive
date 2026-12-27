using Immutive.Invariants;
using Immutive.StructuralView.Editing;

namespace ConfigurationEditor;

internal static class DraftRules
{
    public static IEnumerable<EditProblem> Validate(DraftStructureEditing.Fields0 fields, bool ja,
        Func<QueueValidation.Inputs, (Budget? Pool, IReadOnlyList<Violation> Rules)>? checkPool = null)
    {
        var pool = fields.Pool;
        var rows = fields.Queues;
        var check = new QueueValidation(Read(pool.Minimum), Read(pool.Capacity), rows.Count);
        foreach (int key in rows.Keys())
        {
            var row = rows.ByKey(key);
            check.Add(key, row.Name.Value, Read(row.Slots));
        }
        foreach (var issue in check.Finish(checkPool).Issues)
        {
            // Above 64 both the absolute range and the capacity rule can fail.
            // Preserve both in the result but show the actionable absolute limit once.
            if (issue.Code == "Total" && issue.Value > 64) continue;
            string message = Describe(issue, ja);
            foreach (var path in issue.Paths)
            {
                var problem = path.LastSegment?.MemberId switch
                {
                    nameof(Limits.Minimum) => pool.Minimum.Problem(message),
                    nameof(Limits.Capacity) => pool.Capacity.Problem(message),
                    nameof(QueueRule.Slots) when path[1].Key is int key => rows.ByKey(key).Slots.Problem(message),
                    nameof(QueueRule.Name) when path[1].Key is int key => rows.ByKey(key).Name.Problem(message),
                    _ => new EditProblem("", message)
                };
                yield return problem with { Code = issue.Code };
            }
        }
    }

    private static int? Read(EditField<int> field) => field.TryGetInputValue(out var value) ? value : null;

    internal static string Describe(SettingsIssue issue, bool ja)
    {
        var (code, _, value, capacity, rule) = issue;
        return (code, rule?.Members[0]) switch
        {
            ("QueueName", _) => ja ? "名前は 1～40 文字で、前後の空白や制御文字は使えません。" :
                "Use 1–40 characters without outer spaces or control characters.",
            ("Slots", _) => ja ? $"枠数 {value} は範囲外です。1～64 にしてください。" :
                $"{value} is outside the range of 1 to 64 slots.",
            ("QueueCapacity", _) => ja ? $"このキューの {value} 枠だけで上限の {capacity} 枠を超えています。" :
                $"This queue needs {value} slots, exceeding the capacity of {capacity} slots.",
            ("Order", _) => ja ? $"最小稼働数 {value} が上限 {capacity} を超えています。" :
                $"Minimum {value} exceeds capacity {capacity}.",
            ("RangeAttribute", nameof(Budget.Minimum)) => ja ? $"最小稼働数 {value} は範囲外です。1～64 にしてください。" :
                $"Minimum {value} must be between 1 and 64.",
            ("RangeAttribute", nameof(Budget.Capacity)) => ja ? $"上限 {value} は範囲外です。1～64 にしてください。" :
                $"Capacity {value} must be between 1 and 64.",
            ("RangeAttribute", nameof(Budget.Allocated)) => ja ? $"合計 {value} 枠です。合計を 64 枠以下に減らしてください。" :
                $"The queues require {value} slots. Reduce the total to 64 or fewer.",
            ("Total", _) => ja ? $"上限は {capacity} 枠です。{value} 枠以上にしてください。" :
                $"Capacity is {capacity}. The queues need at least {value} slots.",
            ("QueueId", _) => ja ? "キューの番号は重複しない正の整数にしてください。" :
                "Use a unique positive number for each queue.",
            _ => ja ? "上限と最小稼働数、1～32 件のキューが必要です。" :
                "Supply both worker limits and 1 to 32 queues."
        };
    }
}
