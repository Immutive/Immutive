using System.Collections.Immutable;
using System.ComponentModel.DataAnnotations;
using Immutive.Immutability;
using Immutive.Invariants;
using Immutive.StructuralView;
using Immutive.ValueCollections;

namespace ConfigurationEditor;

[Immutable]
public sealed record Limits(int Minimum, int Capacity);

[Immutable]
public sealed record QueueRule([property: StructureSchemaKey] int Id, string Name, int Slots);

// Drafts can temporarily violate the policy. Commit considers all edits together.
[Immutable, GenerateStructureSchema("workers"), GenerateStructureEdits]
public sealed record Draft(Limits Pool, ImmutableArray<QueueRule> Queues);

[Immutable, GenerateInvariantFactory]
public sealed partial record Budget
{
    [Range(1, 64)] public int Minimum { get; }
    [Range(1, 64)] public int Capacity { get; }
    [Range(1, 64)] public int Allocated { get; }

    [Invariant(nameof(Minimum), nameof(Capacity), Code = "Order")]
    private static bool Ordered(int minimum, int capacity) => minimum <= capacity;

    [Invariant(nameof(Allocated), nameof(Capacity), Code = "Total")]
    private static bool Fits(int allocated, int capacity) => allocated <= capacity;
}

[Immutable]
public sealed record Settings
{
    public Budget Pool { get; }
    public ValueArray<QueueRule> Queues { get; }

    private Settings(Budget pool, ValueArray<QueueRule> queues) => (Pool, Queues) = (pool, queues);

    public const int MaxRows = 32;
    public static bool ValidName(string? text)
    {
        if (text is not { Length: >= 1 and <= 40 } || char.IsWhiteSpace(text[0]) || char.IsWhiteSpace(text[^1]))
            return false;
        for (int i = 0; i < text.Length; i++)
        {
            if (char.IsControl(text[i])) return false;
            if (!char.IsSurrogate(text[i])) continue;
            if (!char.IsSurrogatePair(text, i)) return false;
            i++;
        }
        return true;
    }

    public static Settings? Accept(Draft? draft) => Evaluate(draft).Value;

    public static (Settings? Value, IReadOnlyList<SettingsIssue> Issues) Evaluate(Draft? draft)
    {
        if (draft?.Pool is not { } p || draft.Queues.IsDefaultOrEmpty || draft.Queues.Length > MaxRows)
            return (null, [new("Shape", [draft?.Pool is null ? QueueValidation.Pool : QueueValidation.Queues])]);
        var check = new QueueValidation(p.Minimum, p.Capacity, draft.Queues.Length);
        foreach (var row in draft.Queues)
        {
            if (row is null) return (null, [new("MissingQueue", [QueueValidation.Queues])]);
            check.Add(row.Id, row.Name, row.Slots);
        }
        var (pool, issues) = check.Finish();
        return pool is null ? (null, issues) : (new Settings(pool, new(draft.Queues)), issues);
    }

    public Draft Edit() => new(new(Pool.Minimum, Pool.Capacity), [.. Queues]);
}

// Paths refer to the draft. The generated rule keeps the members of the validated model.
public sealed record SettingsIssue(string Code, ImmutableArray<StructurePath> Paths,
    int? Value = null, int? Capacity = null, Violation? Rule = null);

// One instance per pass. A missing number defers only the rules that need it.
internal sealed class QueueValidation(int? minimum, int? capacity, int count)
{
    internal static readonly StructurePath Pool = StructurePath.Root.AppendMember(nameof(Draft.Pool));
    internal static readonly StructurePath Queues = StructurePath.Root.AppendMember(nameof(Draft.Queues));
    private readonly HashSet<int> ids = new(count);
    private List<SettingsIssue>? issues;
    private int? sum = 0;

    private static StructurePath Slots(int key) => Queues.AppendKey(key).AppendMember(nameof(QueueRule.Slots));

    internal void Add(int key, string? name, int? slots)
    {
        if (key < 1 || !ids.Add(key))
        {
            // A duplicate key cannot identify a unique cell.
            (issues ??= []).Add(new("QueueId", [Queues], key));
            sum = null;
            return;
        }
        if (!Settings.ValidName(name))
            (issues ??= []).Add(new("QueueName", [Queues.AppendKey(key).AppendMember(nameof(QueueRule.Name))]));
        if (slots is < 1 or > 64)
        {
            (issues ??= []).Add(new("Slots", [Slots(key)], slots));
            sum = null;
            return;
        }
        sum += slots;
        if (capacity is >= 1 and <= 64 && slots > capacity)
            (issues ??= []).Add(new("QueueCapacity", [Slots(key)], slots, capacity));
    }

    internal readonly record struct Inputs(int? Minimum, int? Capacity, int? Total)
    {
        internal (Budget? Pool, IReadOnlyList<Violation> Rules) Check()
        {
            // The factory needs three ints. An out-of-range stand-in prevents construction.
            // Finish excludes every diagnostic that depends on a missing input.
            Budget.TryCreate(Minimum ?? -1, Capacity ?? -1, Total ?? -1, out var pool, out var rules);
            return (pool, rules);
        }
    }

    internal (Budget? Pool, IReadOnlyList<SettingsIssue> Issues) Finish(
        Func<Inputs, (Budget? Pool, IReadOnlyList<Violation> Rules)>? checkPool = null)
    {
        var input = new Inputs(minimum, capacity, sum);
        var (pool, rules) = checkPool is null ? input.Check() : checkPool(input);
        foreach (var rule in rules)
        {
            string member = rule.Members[0];
            int? value = member switch
            {
                nameof(Budget.Minimum) => minimum,
                nameof(Budget.Capacity) => capacity,
                nameof(Budget.Allocated) => sum,
                _ => null
            };
            if (value is null || (rule.Code is "Order" or "Total" && capacity is not (>= 1 and <= 64)) ||
                (rule.Code == "Order" && minimum is not (>= 1 and <= 64))) continue;
            // Raising capacity cannot fix the absolute allocation limit.
            ImmutableArray<StructurePath> paths = member switch
            {
                nameof(Budget.Allocated) when rule.Code == "Total" =>
                    [Pool.AppendMember(nameof(Limits.Capacity)), .. ids.Select(Slots)],
                nameof(Budget.Allocated) => [.. ids.Select(Slots)],
                _ => [Pool.AppendMember(member)]
            };
            (issues ??= []).Add(new(rule.Code, paths, value, capacity, rule));
        }
        return issues is null ? (pool, []) : (null, issues.AsReadOnly());
    }
}
