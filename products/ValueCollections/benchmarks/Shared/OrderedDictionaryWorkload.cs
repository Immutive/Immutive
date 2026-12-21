namespace Immutive.ValueCollections.Benchmarks;

// Fixed-size ordered workloads keep the existing core matrix bounded. Every
// mutable standard result is a private copy; the source remains unchanged.
public sealed class OrderedDictionaryWorkload
{
    public const int Count = 4096;

    public OrderedDictionaryWorkload()
    {
        Input = Inputs.Pairs(Count);
        Probes = Inputs.Probes(Input.Select(pair => pair.Key).ToArray());
        Edits = Input.Take(Inputs.EditCount)
            .Select((pair, i) => new KeyValuePair<int, int>(pair.Key, -i - 1)).ToArray();
        Standard = StandardConstruct();
        Value = ValueConstruct();
    }

    public KeyValuePair<int, int>[] Input { get; }
    public int[] Probes { get; }
    public KeyValuePair<int, int>[] Edits { get; }
    public OrderedDictionary<int, int> Standard { get; }
    public ValueOrderedDictionary<int, int> Value { get; }

    public OrderedDictionary<int, int> StandardConstruct() => new(Input);
    public ValueOrderedDictionary<int, int> ValueConstruct() => new(Input);
    public ValueOrderedDictionary<int, int> ValueBuilderConstruct() =>
        new ValueOrderedDictionaryBuilder<int, int>(Input).Build();

    public OrderedDictionary<int, int> StandardReplace()
    {
        var result = new OrderedDictionary<int, int>(Standard);
        result[Edits[0].Key] = Edits[0].Value;
        return result;
    }

    public ValueOrderedDictionary<int, int> ValueReplace() =>
        Value.SetItem(Edits[0].Key, Edits[0].Value);

    public OrderedDictionary<int, int> StandardInsert()
    {
        var result = new OrderedDictionary<int, int>(Standard);
        result.Insert(Count / 2, Inputs.Key(Count), -1);
        return result;
    }

    public ValueOrderedDictionary<int, int> ValueInsert() =>
        Value.Insert(Count / 2, Inputs.Key(Count), -1);

    public OrderedDictionary<int, int> StandardRemove()
    {
        var result = new OrderedDictionary<int, int>(Standard);
        result.RemoveAt(Count / 2);
        return result;
    }

    public ValueOrderedDictionary<int, int> ValueRemove() => Value.RemoveAt(Count / 2);

    public OrderedDictionary<int, int> StandardBatch()
    {
        var result = new OrderedDictionary<int, int>(Standard);
        foreach (var pair in Edits) result[pair.Key] = pair.Value;
        return result;
    }

    public ValueOrderedDictionary<int, int> ValueRepeated()
    {
        var result = Value;
        foreach (var pair in Edits) result = result.SetItem(pair.Key, pair.Value);
        return result;
    }

    public ValueOrderedDictionary<int, int> ValueBatch()
    {
        var builder = new ValueOrderedDictionaryBuilder<int, int>(Value);
        foreach (var pair in Edits) builder[pair.Key] = pair.Value;
        return builder.Build();
    }

    public int StandardIndex()
    {
        int sum = 0;
        for (int i = 0; i < Inputs.ProbeCount; i++) sum += Standard.GetAt((i * 97) % Count).Value;
        return sum;
    }

    public int ValueIndex()
    {
        int sum = 0;
        for (int i = 0; i < Inputs.ProbeCount; i++) sum += Value.GetAt((i * 97) % Count).Value;
        return sum;
    }

    public int StandardEnumerate()
    {
        int sum = 0;
        foreach (var pair in Standard) sum += pair.Value;
        return sum;
    }

    public int ValueEnumerate()
    {
        int sum = 0;
        foreach (var pair in Value) sum += pair.Value;
        return sum;
    }
}
