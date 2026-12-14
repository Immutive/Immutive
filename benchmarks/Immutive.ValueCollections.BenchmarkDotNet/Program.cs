using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Running;
using Immutive.ValueCollections;

BenchmarkSwitcher.FromAssembly(typeof(MapBenchmarks).Assembly).Run(args);

[MemoryDiagnoser]
public class MapBenchmarks
{
    [Params(32, 4096)] public int N { get; set; }
    [ParamsAllValues] public ValueDictionaryStorage Storage { get; set; }
    [Params(false, true)] public bool RandomKeys { get; set; }
    private KeyValuePair<int,int>[] input = null!, updates = null!;
    private IValueDictionary<int,int> a = null!, b = null!;
    private int probe;
    [GlobalSetup] public void Setup()
    {
        var random = new Random(42);
        var keys = Enumerable.Range(0,N).Select(i => RandomKeys ? unchecked(i * 16777619) : i).OrderBy(_=>random.Next()).ToArray();
        input = keys.Select((k,i)=>new KeyValuePair<int,int>(k,i)).ToArray();
        probe = input[N/2].Key;
        updates = input.Take(Math.Min(16,N)).Select(p=>new KeyValuePair<int,int>(p.Key,-1)).ToArray();
        a=Construct();b=Construct();_ = a.GetHashCode();
    }
    [Benchmark] public IValueDictionary<int,int> Construct() => new ValueDictionaryBuilder<int,int>(input,Storage).Build();
    [Benchmark] public int Lookup() => a[probe];
    [Benchmark] public bool EqualsIndependent() => a.Equals(b);
    [Benchmark] public int HashCached() => a.GetHashCode();
    [Benchmark] public int HashUncachedAlgorithm() => ValueEquality.DictionaryHash(a);
    [Benchmark] public IValueDictionary<int,int> Update() => a.SetItem(probe,-1);
    [Benchmark] public IValueDictionary<int,int> Bulk() => a.SetItems(updates);
    [Benchmark] public IValueDictionary<int,int> Builder()
    { var x=a.ToBuilder();x.SetItems(updates);return x.Build(); }
    [Benchmark] public int Enumerate()
    { int sum=0;foreach(var p in a) sum=unchecked(sum+p.Value);return sum; }
}

[MemoryDiagnoser]
public class SequenceBenchmarks
{
    [Params(32,4096)] public int N { get;set; }
    [ParamsAllValues] public ValueListStorage Storage {get;set;}
    private int[] data=null!;
    private IValueList<int> a=null!,b=null!;
    [GlobalSetup] public void Setup(){data=Enumerable.Range(0,N).ToArray();a=Construct();b=Construct();_ = a.GetHashCode();}
    [Benchmark] public IValueList<int> Construct()=>new ValueListBuilder<int>(data,Storage).Build();
    [Benchmark] public int Index()=>a[N/2];
    [Benchmark] public bool Equal()=>a.Equals(b);
    [Benchmark] public int HashCached()=>a.GetHashCode();
    [Benchmark] public int HashUncachedAlgorithm()=>ValueEquality.OrderedHash(a);
    [Benchmark] public IValueList<int> Update()=>a.SetItem(N/2,-1);
    [Benchmark] public int Enumerate(){int sum=0;foreach(int x in a)sum+=x;return sum;}
}

[MemoryDiagnoser]
public class SetBenchmarks
{
    [Params(32,4096)] public int N { get;set; }
    [ParamsAllValues] public ValueSetStorage Storage {get;set;}
    private int[] data=null!;
    private IValueSet<int> a=null!,b=null!;
    [GlobalSetup] public void Setup(){data=Enumerable.Range(0,N).Reverse().ToArray();a=Construct();b=Construct();_ = a.GetHashCode();}
    [Benchmark] public IValueSet<int> Construct()=>new ValueSetBuilder<int>(data,Storage).Build();
    [Benchmark] public bool Lookup()=>a.Contains(N/2);
    [Benchmark] public bool Equal()=>a.Equals(b);
    [Benchmark] public int HashCached()=>a.GetHashCode();
    [Benchmark] public int HashUncachedAlgorithm()=>ValueEquality.SetHash(a);
    [Benchmark] public IValueSet<int> Update()=>a.Add(-1);
    [Benchmark] public int Enumerate(){int sum=0;foreach(int x in a)sum+=x;return sum;}
}


[MemoryDiagnoser]
public class StackAllocationBenchmarks
{
    private ValueStack<int> stack = null!;
    private WrappedStack baseline = null!;
    [GlobalSetup]
    public void Setup()
    {
        stack=ValueStack<int>.Empty;
        baseline=new WrappedStack(System.Collections.Immutable.ImmutableStack<int>.Empty,0);
        for(int i=0;i<4096;i++){stack=stack.Push(i);baseline=baseline.Push(i);}
    }
    [Benchmark] public object WrappedImmutablePush()=>baseline.Push(-1);
    [Benchmark] public object FusedPush()=>stack.Push(-1);
    [Benchmark] public object WrappedImmutablePop()=>baseline.Pop();
    [Benchmark] public object FusedPop()=>stack.Pop();
    // BCL immutable stack wrapper used as an allocation comparison model.
    private sealed class WrappedStack(System.Collections.Immutable.ImmutableStack<int> items,int count)
    {
        private readonly int hash=0,ready=0;
        public int Count{get;}=count;
        public WrappedStack Push(int value)=>new(items.Push(value),checked(Count+1));
        public WrappedStack Pop()=>new(items.Pop(),Count-1);
        public override int GetHashCode()=>HashCode.Combine(hash,ready,Count);
    }
}

[MemoryDiagnoser]
public class SpecializedBenchmarks
{
    [Params(32,4096)] public int N {get;set;}
    private ValueDeque<int> deque=null!;
    private ValueMultiMap<int,int> map=null!;
    private ValuePriorityQueue<int,int> queue=null!;
    private KeyValuePair<int,int>[] pairs=null!;
    private (int,int)[] entries=null!;
    [GlobalSetup]
    public void Setup()
    {
        pairs=Enumerable.Range(0,N).Select(i=>new KeyValuePair<int,int>(i%32,i)).ToArray();
        entries=Enumerable.Range(0,N).Select(i=>(i,i%32)).ToArray();
        deque=new(Enumerable.Range(0,N));map=new(pairs);queue=new(entries);
    }
    [Benchmark] public ValueDeque<int> DequePush()=>deque.AddFirst(-1);
    [Benchmark] public ValueDeque<int> DequePop()=>deque.RemoveLast();
    [Benchmark] public ValueMultiMap<int,int> MultiMapConstruct()=>new(pairs);
    [Benchmark] public ValueMultiMap<int,int> MultiMapAdd()=>map.Add(0,-1);
    [Benchmark] public ValuePriorityQueue<int,int> QueueConstruct()=>new(entries);
    [Benchmark] public ValuePriorityQueue<int,int> QueueEnqueue()=>queue.Enqueue(-1,0);
    [Benchmark] public ValuePriorityQueue<int,int> QueueDequeue()=>queue.Dequeue();
}

[MemoryDiagnoser]
public class StringKeyBenchmarks
{
    [Params(32,4096)] public int N{get;set;}
    [Params(ValueDictionaryStorage.PersistentHash,ValueDictionaryStorage.Hash,ValueDictionaryStorage.Frozen)] public ValueDictionaryStorage Storage{get;set;}
    private KeyValuePair<string,int>[] data=null!;
    private IValueDictionary<string,int> map=null!,other=null!;
    private string probe=null!;
    [GlobalSetup]
    public void Setup()
    {
        data=Enumerable.Range(0,N).Select(i=>new KeyValuePair<string,int>("key-"+i,i)).ToArray();
        map=Construct();
        other=new ValueDictionaryBuilder<string,int>(data.Select(p=>new KeyValuePair<string,int>(p.Key.ToUpperInvariant(),p.Value)),Storage,StringComparer.OrdinalIgnoreCase).Build();
        probe=data[N/2].Key.ToUpperInvariant();
    }
    [Benchmark] public IValueDictionary<string,int> Construct()=>new ValueDictionaryBuilder<string,int>(data,Storage,StringComparer.OrdinalIgnoreCase).Build();
    [Benchmark] public int Lookup()=>map[probe];
    [Benchmark] public bool Equal()=>map.Equals(other);
}

[MemoryDiagnoser]
public class SpecializedConstructionBenchmarks
{
    [Params(4096)] public int N{get;set;}
    private KeyValuePair<int,int>[] pairs=null!;
    private (int,int)[] entries=null!;
    [GlobalSetup] public void Setup()
    {
        pairs=Enumerable.Range(0,N).Select(i=>new KeyValuePair<int,int>(i%32,i)).ToArray();
        entries=Enumerable.Range(0,N).Select(i=>(i,i%32)).ToArray();
    }
    [Benchmark] public ValueMultiMap<int,int> MultiMapRepeated()
    {
        var map=ValueMultiMap<int,int>.Empty;
        foreach(var (k,v) in pairs)map=map.Add(k,v);
        return map;
    }
    [Benchmark] public ValueMultiMap<int,int> MultiMapBulk()=>new(pairs);
    [Benchmark] public ValuePriorityQueue<int,int> QueueRepeated()
    {
        var queue=ValuePriorityQueue<int,int>.Empty;
        foreach(var (e,p) in entries)queue=queue.Enqueue(e,p);
        return queue;
    }
    [Benchmark] public ValuePriorityQueue<int,int> QueueBulk()=>new(entries);
}


[MemoryDiagnoser]
public class SpecializedBuilderBenchmarks
{
    private ValueMultiMap<int,int> map=null!;
    private ValuePriorityQueue<int,int> queue=null!;
    private ValueDeque<int> deque=null!;
    [GlobalSetup] public void Setup()
    {
        map=new(Enumerable.Range(0,4096).Select(i=>new KeyValuePair<int,int>(i%32,i)));
        queue=new(Enumerable.Range(0,4096).Select(i=>(i,i%32)));
        deque=new(Enumerable.Range(0,4096));
    }
    [Benchmark] public IValueMultiMap<int,int> MultiMapEdit()
    {var b=map.ToBuilder();for(int i=0;i<128;i++)b.Add(i%32,-i-1);return b.Build();}
    [Benchmark] public IValueMultiMap<int,int> MultiMapRepeated()
    {var b=map;for(int i=0;i<128;i++)b=b.Add(i%32,-i-1);return b;}
    [Benchmark] public IValuePriorityQueue<int,int> QueueEdit()
    {var b=queue.ToBuilder();for(int i=0;i<128;i++)b.Enqueue(-i-1,i%32);return b.Build();}
    [Benchmark] public IValuePriorityQueue<int,int> QueueRepeated()
    {var b=queue;for(int i=0;i<128;i++)b=b.Enqueue(-i-1,i%32);return b;}
    [Benchmark] public IValueDeque<int> DequeEdit()
    {var b=deque.ToBuilder();for(int i=0;i<128;i++)b.AddFirst(-i-1);return b.Build();}
    [Benchmark] public IValueDeque<int> DequeRepeated()
    {var b=deque;for(int i=0;i<128;i++)b=b.AddFirst(-i-1);return b;}
    [Benchmark] public int EnumerateDeque(){int sum=0;foreach(var x in deque)sum+=x;return sum;}
    [Benchmark] public int EnumerateMultiMap(){int sum=0;foreach(var x in map)sum+=x.Value.Count;return sum;}
    [Benchmark] public int EnumerateQueue(){int sum=0;foreach(var x in queue)sum+=x.Element;return sum;}
}

[MemoryDiagnoser]
public class EqualityEdgeBenchmarks
{
    private ValueStack<int> tail=null!,sharedA=null!,sharedB=null!,independent=null!,unequal=null!;
    private ValueArray<int> array=null!;
    private IValueList<int> iface=null!;
    private ValueHashSet<int> collisionA=null!,collisionB=null!;
    private sealed class CollisionComparer:IEqualityComparer<int>
    {public bool Equals(int a,int b)=>a==b;public int GetHashCode(int x)=>x&15;}
    [GlobalSetup] public void Setup()
    {
        tail=new(Enumerable.Range(0,4096));sharedA=tail.Push(-1);sharedB=tail.Push(-1);
        independent=new(sharedA.ToArray());unequal=tail.Push(-2);
        array=new(Enumerable.Range(0,4096));iface=array;
        var c=new CollisionComparer();collisionA=new(Enumerable.Range(0,1024),c);collisionB=new(Enumerable.Range(0,1024).Reverse(),c);
    }
    [Benchmark] public bool StackSharedTail()=>sharedA.Equals(sharedB);
    [Benchmark] public bool StackIndependent()=>sharedA.Equals(independent);
    [Benchmark] public bool StackUnequalFirst()=>sharedA.Equals(unequal);
    [Benchmark] public int ConcreteEnumeration(){int sum=0;foreach(var x in array)sum+=x;return sum;}
    [Benchmark] public int InterfaceEnumeration(){int sum=0;foreach(var x in iface)sum+=x;return sum;}
    [Benchmark] public bool CollisionSetEquality()=>collisionA.Equals(collisionB);
}
