using System.Collections.Immutable;

namespace Immutive.ValueCollections.Benchmarks;

public sealed class SpecializedWorkload
{
    public SpecializedWorkload(int count = 4096)
    {
        Input = Enumerable.Range(0, count).ToArray();
        Pairs = Input.Select(i => new KeyValuePair<int, int>(i % 32, i)).ToArray();
        Entries = Input.Select(i => (Element: i, Priority: i % 32)).ToArray();
        Deque = new(Input);
        MultiMap = new(Pairs);
        PriorityQueue = new(Entries);
        Stack = new(Input);
        StandardStack = ImmutableStack.CreateRange(Input.Reverse());
        Queue = new(Input);
        StandardQueue = ImmutableQueue.CreateRange(Input);
    }

    public int[] Input { get; }
    public KeyValuePair<int, int>[] Pairs { get; }
    public (int Element, int Priority)[] Entries { get; }
    public ValueDeque<int> Deque { get; }
    public ValueMultiMap<int, int> MultiMap { get; }
    public ValuePriorityQueue<int, int> PriorityQueue { get; }
    public ValueStack<int> Stack { get; }
    public ImmutableStack<int> StandardStack { get; }
    public ValueQueue<int> Queue { get; }
    public ImmutableQueue<int> StandardQueue { get; }

    public ValueDeque<int> DequeBatch()
    {
        var builder = Deque.ToBuilder();
        for (int i = 0; i < Inputs.EditCount; i++) builder.AddFirst(-i - 1);
        return builder.Build();
    }

    public ValueDeque<int> DequeRepeated()
    {
        var result = Deque;
        for (int i = 0; i < Inputs.EditCount; i++) result = result.AddFirst(-i - 1);
        return result;
    }

    public ValueMultiMap<int, int> MultiMapConstruct() => new(Pairs);

    public ValueMultiMap<int, int> MultiMapBuilderConstruct()
    {
        var builder = new ValueMultiMapBuilder<int, int>();
        foreach (var (key, value) in Pairs) builder.Add(key, value);
        return builder.Build();
    }

    public ValueMultiMap<int, int> MultiMapBatch()
    {
        var builder = MultiMap.ToBuilder();
        for (int i = 0; i < Inputs.EditCount; i++) builder.Add(i % 32, -i - 1);
        return builder.Build();
    }

    public ValueMultiMap<int, int> MultiMapRepeated()
    {
        var result = MultiMap;
        for (int i = 0; i < Inputs.EditCount; i++) result = result.Add(i % 32, -i - 1);
        return result;
    }

    public ValuePriorityQueue<int, int> PriorityConstruct() => new(Entries);

    public ValuePriorityQueue<int, int> PriorityBuilderConstruct()
    {
        var builder = new ValuePriorityQueueBuilder<int, int>();
        foreach (var (element, priority) in Entries) builder.Enqueue(element, priority);
        return builder.Build();
    }

    public ValuePriorityQueue<int, int> PriorityBatch()
    {
        var builder = PriorityQueue.ToBuilder();
        for (int i = 0; i < Inputs.EditCount; i++) builder.Enqueue(-i - 1, i % 32);
        return builder.Build();
    }

    public ValuePriorityQueue<int, int> PriorityRepeated()
    {
        var result = PriorityQueue;
        for (int i = 0; i < Inputs.EditCount; i++) result = result.Enqueue(-i - 1, i % 32);
        return result;
    }
}
