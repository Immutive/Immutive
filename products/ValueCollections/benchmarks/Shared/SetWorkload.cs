using System.Collections.Frozen;
using System.Collections.Immutable;

namespace Immutive.ValueCollections.Benchmarks;

public sealed class SetWorkload
{
    public SetWorkload(int count, ValueSetStorage storage)
    {
        Storage = storage;
        Input = Inputs.Items(count);
        Probes = Inputs.Probes(Input);
        Edits = Enumerable.Range(count, Inputs.EditCount).Select(Inputs.Key).ToArray();
        Standard = StandardConstruct();
        Value = ValueConstruct();
    }

    public ValueSetStorage Storage { get; }
    public int[] Input { get; }
    public int[] Probes { get; }
    public int[] Edits { get; }
    public IReadOnlySet<int> Standard { get; }
    public IValueSet<int> Value { get; }

    public IReadOnlySet<int> StandardConstruct() => Storage switch
    {
        ValueSetStorage.PersistentHash => Input.ToImmutableHashSet(),
        ValueSetStorage.Hash => new HashSet<int>(Input),
        ValueSetStorage.Sorted => Input.ToImmutableSortedSet(),
        ValueSetStorage.Frozen => Input.ToFrozenSet(),
        _ => throw new ArgumentOutOfRangeException(nameof(Storage))
    };

    public IValueSet<int> ValueConstruct() => Storage switch
    {
        ValueSetStorage.PersistentHash => new ValueSet<int>(Input),
        ValueSetStorage.Hash => new ValueHashSet<int>(Input),
        ValueSetStorage.Sorted => new ValueSortedSet<int>(Input),
        ValueSetStorage.Frozen => new ValueFrozenSet<int>(Input),
        _ => throw new ArgumentOutOfRangeException(nameof(Storage))
    };

    public IValueSet<int> ValueBuilderConstruct() => new ValueSetBuilder<int>(Input, Storage).Build();

    public IReadOnlySet<int> StandardUpdate()
    {
        switch (Storage)
        {
            case ValueSetStorage.PersistentHash:
                return ((ImmutableHashSet<int>)Standard).Add(Edits[0]);
            case ValueSetStorage.Sorted:
                return ((ImmutableSortedSet<int>)Standard).Add(Edits[0]);
            case ValueSetStorage.Hash:
                var hash = new HashSet<int>(Standard);
                hash.Add(Edits[0]);
                return hash;
            case ValueSetStorage.Frozen:
                return Standard.Append(Edits[0]).ToFrozenSet();
            default:
                throw new ArgumentOutOfRangeException(nameof(Storage));
        }
    }

    public IValueSet<int> ValueUpdate() => Value.Add(Edits[0]);

    public IReadOnlySet<int> StandardBatch()
    {
        switch (Storage)
        {
            case ValueSetStorage.PersistentHash:
                var persistent = ((ImmutableHashSet<int>)Standard).ToBuilder();
                persistent.UnionWith(Edits);
                return persistent.ToImmutable();
            case ValueSetStorage.Sorted:
                var sorted = ((ImmutableSortedSet<int>)Standard).ToBuilder();
                sorted.UnionWith(Edits);
                return sorted.ToImmutable();
            case ValueSetStorage.Hash:
                var hash = new HashSet<int>(Standard);
                hash.UnionWith(Edits);
                return hash;
            case ValueSetStorage.Frozen:
                var buffer = new HashSet<int>(Standard);
                buffer.UnionWith(Edits);
                return buffer.ToFrozenSet();
            default:
                throw new ArgumentOutOfRangeException(nameof(Storage));
        }
    }

    public IValueSet<int> ValueBatch()
    {
        var builder = Value.ToBuilder();
        builder.UnionWith(Edits);
        return builder.Build();
    }

    public IValueSet<int> ValueRepeated()
    {
        var value = Value;
        foreach (int item in Edits) value = value.Add(item);
        return value;
    }
}
