using System.Collections.Frozen;
using System.Collections.Immutable;

namespace Immutive.ValueCollections.Benchmarks;

public sealed class DictionaryWorkload
{
    public DictionaryWorkload(int count, ValueDictionaryStorage storage)
    {
        Storage = storage;
        Input = Inputs.Pairs(count);
        Probes = Inputs.Probes(Input.Select(pair => pair.Key).ToArray());
        Edits = Input.Take(Inputs.EditCount)
            .Select((pair, i) => new KeyValuePair<int, int>(pair.Key, -i - 1)).ToArray();
        Standard = StandardConstruct();
        Value = ValueConstruct();
    }

    public ValueDictionaryStorage Storage { get; }
    public KeyValuePair<int, int>[] Input { get; }
    public int[] Probes { get; }
    public KeyValuePair<int, int>[] Edits { get; }
    public IReadOnlyDictionary<int, int> Standard { get; }
    public IValueDictionary<int, int> Value { get; }

    public IReadOnlyDictionary<int, int> StandardConstruct() => CreateStandard(Input, Storage);
    public IValueDictionary<int, int> ValueConstruct() => CreateValue(Input, Storage);
    public IValueDictionary<int, int> ValueBuilderConstruct() =>
        new ValueDictionaryBuilder<int, int>(Input, Storage).Build();

    public static IReadOnlyDictionary<int, int> CreateStandard(
        KeyValuePair<int, int>[] input, ValueDictionaryStorage storage) => storage switch
    {
        ValueDictionaryStorage.PersistentHash => input.ToImmutableDictionary(),
        ValueDictionaryStorage.Hash => new Dictionary<int, int>(input),
        ValueDictionaryStorage.Sorted => input.ToImmutableSortedDictionary(),
        ValueDictionaryStorage.SortedArray => new SortedList<int, int>(new Dictionary<int, int>(input)),
        ValueDictionaryStorage.Frozen => input.ToFrozenDictionary(),
        _ => throw new ArgumentOutOfRangeException(nameof(storage))
    };

    public static IValueDictionary<int, int> CreateValue(
        KeyValuePair<int, int>[] input, ValueDictionaryStorage storage) => storage switch
    {
        ValueDictionaryStorage.PersistentHash => new ValueDictionary<int, int>(input),
        ValueDictionaryStorage.Hash => new ValueHashDictionary<int, int>(input),
        ValueDictionaryStorage.Sorted => new ValueSortedDictionary<int, int>(input),
        ValueDictionaryStorage.SortedArray => new ValueSortedArrayDictionary<int, int>(input),
        ValueDictionaryStorage.Frozen => new ValueFrozenDictionary<int, int>(input),
        _ => throw new ArgumentOutOfRangeException(nameof(storage))
    };

    // Each mutable BCL result is privately copied, edited, then handed off. The
    // original always survives unchanged; no mutable edit buffer escapes here.
    public static IReadOnlyDictionary<int, int> StandardSetItem(
        IReadOnlyDictionary<int, int> source, ValueDictionaryStorage storage, int key, int value)
    {
        switch (storage)
        {
            case ValueDictionaryStorage.PersistentHash:
                return ((ImmutableDictionary<int, int>)source).SetItem(key, value);
            case ValueDictionaryStorage.Sorted:
                return ((ImmutableSortedDictionary<int, int>)source).SetItem(key, value);
            case ValueDictionaryStorage.SortedArray:
                var sorted = new SortedList<int, int>((SortedList<int, int>)source);
                sorted[key] = value;
                return sorted;
            case ValueDictionaryStorage.Hash:
                var hash = new Dictionary<int, int>((Dictionary<int, int>)source);
                hash[key] = value;
                return hash;
            case ValueDictionaryStorage.Frozen:
                var buffer = new Dictionary<int, int>(source);
                buffer[key] = value;
                return buffer.ToFrozenDictionary();
            default:
                throw new ArgumentOutOfRangeException(nameof(storage));
        }
    }

    public IReadOnlyDictionary<int, int> StandardUpdate() =>
        StandardSetItem(Standard, Storage, Edits[0].Key, Edits[0].Value);

    public IValueDictionary<int, int> ValueUpdate() => Value.SetItem(Edits[0].Key, Edits[0].Value);

    public IReadOnlyDictionary<int, int> StandardBatch()
    {
        switch (Storage)
        {
            case ValueDictionaryStorage.PersistentHash:
                var persistent = ((ImmutableDictionary<int, int>)Standard).ToBuilder();
                foreach (var (key, value) in Edits) persistent[key] = value;
                return persistent.ToImmutable();
            case ValueDictionaryStorage.Sorted:
                var tree = ((ImmutableSortedDictionary<int, int>)Standard).ToBuilder();
                foreach (var (key, value) in Edits) tree[key] = value;
                return tree.ToImmutable();
            case ValueDictionaryStorage.SortedArray:
                var sorted = new SortedList<int, int>((SortedList<int, int>)Standard);
                foreach (var (key, value) in Edits) sorted[key] = value;
                return sorted;
            case ValueDictionaryStorage.Hash:
                var hash = new Dictionary<int, int>((Dictionary<int, int>)Standard);
                foreach (var (key, value) in Edits) hash[key] = value;
                return hash;
            case ValueDictionaryStorage.Frozen:
                var buffer = new Dictionary<int, int>(Standard);
                foreach (var (key, value) in Edits) buffer[key] = value;
                return buffer.ToFrozenDictionary();
            default:
                throw new ArgumentOutOfRangeException(nameof(Storage));
        }
    }

    public IValueDictionary<int, int> ValueBatch()
    {
        var builder = Value.ToBuilder();
        builder.SetItems(Edits);
        return builder.Build();
    }

    public IValueDictionary<int, int> ValueRepeated()
    {
        var value = Value;
        foreach (var pair in Edits) value = value.SetItem(pair.Key, pair.Value);
        return value;
    }
}
