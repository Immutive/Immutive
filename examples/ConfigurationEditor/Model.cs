using System.Collections.Immutable;
using System.ComponentModel.DataAnnotations;
using Immutive.Immutability;
using Immutive.Invariants;
using Immutive.StructuralView;
using Immutive.StructuralView.Editing;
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
            return (null, [new("Shape", EditTargets.At(draft?.Pool is null ? QueueValidation.Pool : QueueValidation.Queues))]);
        var check = new QueueValidation(p.Minimum, p.Capacity, draft.Queues.Length);
        foreach (var row in draft.Queues)
        {
            if (row is null) return (null, [new("MissingQueue", EditTargets.At(QueueValidation.Queues))]);
            check.Add(row.Id, row.Name, row.Slots);
        }
        var (pool, issues) = check.Finish();
        return pool is null ? (null, issues) : (new Settings(pool, new(draft.Queues)), issues);
    }

    public Draft Edit() => new(new(Pool.Minimum, Pool.Capacity), [.. Queues]);
}

// Paths refer to the draft. The generated rule keeps the members of the validated model.
public sealed record SettingsIssue(string Code, EditTargets Paths,
    int? Value = null, int? Capacity = null, Violation? Rule = null);

// One instance per pass. A missing number defers only the rules that need it.
internal sealed class QueueValidation(int? minimum, int? capacity, int count)
{
    internal static readonly StructurePath Pool = StructurePath.Root.AppendMember(nameof(Draft.Pool));
    internal static readonly StructurePath Queues = StructurePath.Root.AppendMember(nameof(Draft.Queues));
    private readonly HashSet<int> ids = new(count);
    private static readonly StructurePath Capacity = Pool.AppendMember(nameof(Limits.Capacity));
    private bool ValidCapacity => capacity is >= 1 and <= 64;
    private List<SettingsIssue>? issues = count == 0 ? [new("Shape", EditTargets.At(Queues))] : null;
    private int? sum = count == 0 ? null : 0;

    internal void Add(int key, string? name, int? slots)
    {
        bool identified = key > 0 && ids.Add(key);
        if (!identified)
        {
            // A later duplicate also invalidates the first occurrence's cell targets.
            if (key > 0 && issues != null)
                for (int i = 0; i < issues.Count; i++)
                    if (issues[i].Paths[0] is [_, { Key: int id }, _] && id == key)
                        issues[i] = issues[i] with { Paths = EditTargets.At(Queues) };
            (issues ??= []).Add(new("QueueId", EditTargets.At(Queues), key));
            sum = null;
        }
        EditTargets Target(string member) => identified
            ? EditTargets.Rows(Queues, [key], member) : EditTargets.At(Queues);
        if (!Settings.ValidName(name))
            (issues ??= []).Add(new("QueueName", Target(nameof(QueueRule.Name))));
        if (slots is < 1 or > 64)
        {
            (issues ??= []).Add(new("Slots", Target(nameof(QueueRule.Slots)), slots));
            sum = null;
            return;
        }
        sum += slots;
        if (ValidCapacity && slots > capacity)
            (issues ??= []).Add(new("QueueCapacity", Target(nameof(QueueRule.Slots)), slots, capacity));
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
            // The declaration identifies the dependencies. Only a relative limit can be fixed by raising capacity.
            bool relative = rule.Members is [_, nameof(Budget.Capacity)];
            if (relative && !ValidCapacity) continue;
            int? value = rule.Members[0] switch
            {
                nameof(Budget.Minimum) when !relative || minimum is >= 1 and <= 64 => minimum,
                nameof(Budget.Capacity) => capacity,
                nameof(Budget.Allocated) => sum,
                _ => null
            };
            if (value is null) continue;
            var paths = rule.Members[0] == nameof(Budget.Allocated)
                ? EditTargets.Rows(Queues, ids, nameof(QueueRule.Slots), relative ? Capacity : null)
                : EditTargets.At(Pool.AppendMember(rule.Members[0]));
            var issue = new SettingsIssue(rule.Code, paths, value, capacity, rule);
            if (issues is null && rules.Count == 1) return (null, [issue]);
            (issues ??= []).Add(issue);
        }
        return issues is null ? (pool, []) : (null, issues.AsReadOnly());
    }
}
