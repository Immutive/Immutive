using System.Collections.Immutable;

namespace Immutive.ValueCollections.Benchmarks;

public sealed class SequenceWorkload
{
    public SequenceWorkload(int count)
    {
        Input = Enumerable.Range(0, count).ToArray();
        Indices = Enumerable.Range(0, Inputs.ProbeCount).Select(i => (i * 97) % count).ToArray();
        StandardArray = ArrayConstruct();
        StandardList = ListConstruct();
        ValueArray = ValueArrayConstruct();
        ValueList = ValueListConstruct();
    }

    public int[] Input { get; }
    public int[] Indices { get; }
    public ImmutableArray<int> StandardArray { get; }
    public ImmutableList<int> StandardList { get; }
    public ValueArray<int> ValueArray { get; }
    public ValueList<int> ValueList { get; }

    public ImmutableArray<int> ArrayConstruct() => ImmutableArray.CreateRange(Input);
    public ImmutableList<int> ListConstruct() => ImmutableList.CreateRange(Input);
    public ValueArray<int> ValueArrayConstruct() => new(Input);
    public ValueList<int> ValueListConstruct() => new(Input);
    public IValueList<int> ValueArrayBuilderConstruct() => new ValueListBuilder<int>(Input, ValueListStorage.Array).Build();
    public IValueList<int> ValueListBuilderConstruct() => new ValueListBuilder<int>(Input).Build();

    public int ArrayIndex()
    {
        int sum = 0;
        foreach (int index in Indices) sum += StandardArray[index];
        return sum;
    }

    public int ValueArrayIndex()
    {
        int sum = 0;
        foreach (int index in Indices) sum += ValueArray[index];
        return sum;
    }

    public int ListIndex()
    {
        int sum = 0;
        foreach (int index in Indices) sum += StandardList[index];
        return sum;
    }

    public int ValueListIndex()
    {
        int sum = 0;
        foreach (int index in Indices) sum += ValueList[index];
        return sum;
    }

    public ImmutableArray<int> ArrayBatch()
    {
        var builder = StandardArray.ToBuilder();
        for (int i = 0; i < Inputs.EditCount; i++) builder[i] = -i - 1;
        return builder.ToImmutable();
    }

    public ImmutableList<int> ListBatch()
    {
        var list = StandardList.ToBuilder();
        for (int i = 0; i < Inputs.EditCount; i++) list[i] = -i - 1;
        return list.ToImmutable();
    }

    // Only the semantic smoke needs a common enumeration type. Timed array
    // benchmarks call ArrayBatch directly and keep the struct return type.
    public IEnumerable<int> StandardBatch(ValueListStorage storage) =>
        storage == ValueListStorage.Array ? ArrayBatch() : ListBatch();

    public IValueList<int> ValueBatch(ValueListStorage storage)
    {
        IValueList<int> value = storage == ValueListStorage.Array ? ValueArray : ValueList;
        var builder = value.ToBuilder();
        for (int i = 0; i < Inputs.EditCount; i++) builder[i] = -i - 1;
        return builder.Build();
    }

    public IValueList<int> ValueRepeated(ValueListStorage storage)
    {
        IValueList<int> value = storage == ValueListStorage.Array ? ValueArray : ValueList;
        for (int i = 0; i < Inputs.EditCount; i++) value = value.SetItem(i, -i - 1);
        return value;
    }
}
