using System.Collections.Immutable;

namespace Immutive.ValueCollections.Benchmarks;

public enum ContentKind
{
    Array,
    PersistentList,
    PersistentSet,
    HashSet,
    PersistentDictionary,
    HashDictionary,
    Queue,
    OrderedDictionary
}

public sealed class ContentWorkload
{
    public ContentWorkload(ContentKind kind, int count = 4096)
    {
        Kind = kind;
        Input = Inputs.Items(count);
        Pairs = Input.Select((key, i) => new KeyValuePair<int, int>(key, i)).ToArray();
    }

    public ContentKind Kind { get; }
    public int[] Input { get; }
    public KeyValuePair<int, int>[] Pairs { get; }

    public object CreateValue() => Kind switch
    {
        ContentKind.Array => new ValueArray<int>(Input),
        ContentKind.PersistentList => new ValueList<int>(Input),
        ContentKind.PersistentSet => new ValueSet<int>(Input),
        ContentKind.HashSet => new ValueHashSet<int>(Input),
        ContentKind.PersistentDictionary => new ValueDictionary<int, int>(Pairs),
        ContentKind.HashDictionary => new ValueHashDictionary<int, int>(Pairs),
        ContentKind.Queue => new ValueQueue<int>(Input),
        ContentKind.OrderedDictionary => new ValueOrderedDictionary<int, int>(Pairs),
        _ => throw new ArgumentOutOfRangeException(nameof(Kind))
    };

    public object CreateStandard() => Kind switch
    {
        ContentKind.Array => ImmutableArray.CreateRange(Input),
        ContentKind.PersistentList => ImmutableList.CreateRange(Input),
        ContentKind.PersistentSet => ImmutableHashSet.CreateRange(Input),
        ContentKind.HashSet => new HashSet<int>(Input),
        ContentKind.PersistentDictionary => Pairs.ToImmutableDictionary(),
        ContentKind.HashDictionary => new Dictionary<int, int>(Pairs),
        ContentKind.Queue => ImmutableQueue.CreateRange(Input),
        ContentKind.OrderedDictionary => new OrderedDictionary<int, int>(Pairs),
        _ => throw new ArgumentOutOfRangeException(nameof(Kind))
    };

    // Content equality, not the BCL collection object's reference identity.
    // The workload has identical default int policies and independent storage.
    public bool StandardEquals(object left, object right) => Kind switch
    {
        ContentKind.Array => ((ImmutableArray<int>)left).AsSpan().SequenceEqual(((ImmutableArray<int>)right).AsSpan()),
        ContentKind.PersistentList => ((ImmutableList<int>)left).SequenceEqual((ImmutableList<int>)right),
        ContentKind.PersistentSet => ((ImmutableHashSet<int>)left).SetEquals((ImmutableHashSet<int>)right),
        ContentKind.HashSet => ((HashSet<int>)left).SetEquals((HashSet<int>)right),
        ContentKind.PersistentDictionary or ContentKind.HashDictionary =>
            Inputs.DictionaryEqual((IReadOnlyDictionary<int, int>)left, (IReadOnlyDictionary<int, int>)right),
        ContentKind.Queue => ((ImmutableQueue<int>)left).SequenceEqual((ImmutableQueue<int>)right),
        ContentKind.OrderedDictionary => ((OrderedDictionary<int, int>)left).SequenceEqual((OrderedDictionary<int, int>)right),
        _ => throw new ArgumentOutOfRangeException(nameof(Kind))
    };
}
