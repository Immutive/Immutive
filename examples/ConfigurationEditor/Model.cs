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

    public static Settings? Accept(Draft? draft)
    {
        if (draft?.Pool is not { } p || draft.Queues.IsDefaultOrEmpty || draft.Queues.Length > MaxRows) return null;
        var ids = new HashSet<int>(draft.Queues.Length);
        int sum = 0;
        foreach (var row in draft.Queues)
        {
            if (row is null || row.Id < 1 || !ids.Add(row.Id) || !ValidName(row.Name) || row.Slots is < 1 or > 64)
                return null;
            sum += row.Slots;
        }
        return Budget.TryCreate(p.Minimum, p.Capacity, sum, out var pool, out _)
            ? new Settings(pool, new(draft.Queues)) : null;
    }

    public Draft Edit() => new(new(Pool.Minimum, Pool.Capacity), [.. Queues]);
}
