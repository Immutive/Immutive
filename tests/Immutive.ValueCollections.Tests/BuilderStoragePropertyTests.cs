using Xunit;

namespace Immutive.ValueCollections.Tests;

public sealed class BuilderStoragePropertyTests
{
    private sealed class CollisionPolicy : IEqualityComparer<string>, IComparer<string>
    {
        public bool Equals(string? a,string? b)=>StringComparer.OrdinalIgnoreCase.Equals(a,b);
        public int GetHashCode(string x)=>x is null?0:1;
        public int Compare(string? a,string? b)=>StringComparer.OrdinalIgnoreCase.Compare(a,b);
    }

    [Theory]
    [InlineData(42)]
    [InlineData(314159)]
    public void Every_map_builder_storage_matches_independent_model(int seed)
    {
        var r=new Random(seed);var p=new CollisionPolicy();
        var reference=new Dictionary<string,string?>(p);
        var builders=((ValueDictionaryStorage[])Enum.GetValues(typeof(ValueDictionaryStorage))).Select(s=>new ValueDictionaryBuilder<string,string?>(
            s,p,StringComparer.OrdinalIgnoreCase,s is ValueDictionaryStorage.Sorted or ValueDictionaryStorage.SortedArray?p:null)).ToArray();
        var history=new List<(IValueDictionary<string,string?>[] Snapshots,Dictionary<string,string?> Model)>();
        for(int i=0;i<300;i++)
        {
            string key=(i%2==0?"K":"k")+r.Next(40);string? value=i%5==0?null:(i%2==0?"V":"v")+r.Next(20);
            if(i%71==0){reference.Clear();foreach(var b in builders)b.Clear();}
            else if(r.Next(3)==0){var expected=reference.Remove(key);foreach(var b in builders)Assert.Equal(expected,b.Remove(key));}
            else{reference[key]=value;foreach(var b in builders)b[key]=value;}
            if(i%7!=0)continue;
            var snapshots=builders.Select(b=>b.Build()).ToArray();
            ValidateMaps(snapshots,reference,p);
            history.Add((snapshots,new(reference,p)));
        }
        ValidateMaps(builders.Select(b=>b.Build()).ToArray(),reference,p);
        foreach(var (snapshots,model) in history)ValidateMaps(snapshots,model,p);
    }

    private static void ValidateMaps(IValueDictionary<string,string?>[] values,Dictionary<string,string?> reference,CollisionPolicy policy)
    {
        foreach(var a in values)
        {
            Assert.Same(policy,a.KeyComparer);Assert.Same(StringComparer.OrdinalIgnoreCase,a.ValueComparer);
            Assert.Equal(reference.Count,a.Count);Assert.True(a.Equals(a));
            foreach(var (key,value) in reference)Assert.True(StringComparer.OrdinalIgnoreCase.Equals(value,a[key]));
        }
        // Race the first hash calculation on each newly built snapshot.
        var hashes=new int[values.Length,8];
        Parallel.For(0,values.Length*8,j=>hashes[j/8,j%8]=values[j/8].GetHashCode());
        for(int j=0;j<values.Length;j++)
        {
            for(int k=0;k<8;k++)Assert.Equal(hashes[0,0],hashes[j,k]);
            foreach(var b in values){Assert.True(values[j].Equals(b));Assert.True(b.Equals(values[j]));}
        }
        for(int j=2;j<values.Length;j++)
            Assert.True(values[0].Equals(values[1])&&values[1].Equals(values[j])&&values[0].Equals(values[j]));
    }

    [Theory]
    [InlineData(17)]
    [InlineData(2026)]
    public void Every_set_builder_storage_matches_independent_model(int seed)
    {
        var r=new Random(seed);var p=new CollisionPolicy();var reference=new HashSet<string>(p);
        var builders=((ValueSetStorage[])Enum.GetValues(typeof(ValueSetStorage))).Select(s=>new ValueSetBuilder<string>(s,p,s==ValueSetStorage.Sorted?p:null)).ToArray();
        var history=new List<(IValueSet<string>[] Snapshots,HashSet<string> Model)>();
        for(int i=0;i<250;i++)
        {
            string[] other=Enumerable.Range(0,r.Next(10)).Select(j=>(j%2==0?"K":"k")+r.Next(24)).ToArray();
            switch(r.Next(5))
            {
                case 0:reference.UnionWith(other);foreach(var b in builders)b.UnionWith(other);break;
                case 1:reference.IntersectWith(other);foreach(var b in builders)b.IntersectWith(other);break;
                case 2:reference.ExceptWith(other);foreach(var b in builders)b.ExceptWith(other);break;
                case 3:reference.SymmetricExceptWith(other);foreach(var b in builders)b.SymmetricExceptWith(other);break;
                default:reference.Clear();foreach(var b in builders)b.Clear();break;
            }
            if(i%5!=0)continue;
            var snapshots=builders.Select(b=>b.Build()).ToArray();ValidateSets(snapshots,reference,p);
            history.Add((snapshots,new(reference,p)));
        }
        foreach(var (snapshots,model) in history)ValidateSets(snapshots,model,p);
    }

    private static void ValidateSets(IValueSet<string>[] values,HashSet<string> reference,CollisionPolicy p)
    {
        foreach(var a in values)
        {
            Assert.Same(p,a.ElementComparer);Assert.True(a.SetEquals(reference));Assert.True(a.Equals(a));
            foreach(var b in values){Assert.True(a.Equals(b));Assert.True(b.Equals(a));Assert.Equal(a.GetHashCode(),b.GetHashCode());}
        }
        Assert.True(values[0].Equals(values[1])&&values[1].Equals(values[2])&&values[0].Equals(values[2]));
    }

    [Theory]
    [InlineData(55)]
    [InlineData(107)]
    public void List_stack_queue_builders_preserve_nullable_values_and_snapshots(int seed)
    {
        var r=new Random(seed);var p=StringComparer.OrdinalIgnoreCase;
        var list=new List<string?>();var stack=new Stack<string?>();var queue=new Queue<string?>();
        var lb=((ValueListStorage[])Enum.GetValues(typeof(ValueListStorage))).Select(s=>new ValueListBuilder<string?>(s,p)).ToArray();
        var sb=new ValueStackBuilder<string?>(p);var qb=new ValueQueueBuilder<string?>(p);
        var old=new List<(IValueList<string?>[] Lists,IValueStack<string?> Stack,IValueQueue<string?> Queue,string?[] L,string?[] S,string?[] Q)>();
        for(int i=0;i<300;i++)
        {
            string? value=i%5==0?null:"v"+r.Next(25);
            if(list.Count>0&&r.Next(3)==0){int index=r.Next(list.Count);list.RemoveAt(index);foreach(var b in lb)b.RemoveAt(index);}
            else{int index=r.Next(list.Count+1);list.Insert(index,value);foreach(var b in lb)b.Insert(index,value);}
            if(stack.Count>0&&r.Next(3)==0)Assert.Equal(stack.Pop(),sb.Pop());else{stack.Push(value);sb.Push(value);}
            if(queue.Count>0&&r.Next(3)==0)Assert.Equal(queue.Dequeue(),qb.Dequeue());else{queue.Enqueue(value);qb.Enqueue(value);}
            if(i%11!=0)continue;
            var lists=lb.Select(b=>b.Build()).ToArray();var s=sb.Build();var q=qb.Build();
            Assert.True(lists[0].Equals(lists[1]));Assert.Equal(lists[0].GetHashCode(),lists[1].GetHashCode());
            Assert.Same(p,s.ElementComparer);Assert.Same(p,q.ElementComparer);
            old.Add((lists,s,q,list.ToArray(),stack.ToArray(),queue.ToArray()));
        }
        foreach(var (lists,s,q,l,st,qu) in old)
        {
            foreach(var a in lists){Assert.Equal(l,a.ToArray());Assert.Same(p,a.ElementComparer);}
            Assert.Equal(st,s.ToArray());Assert.Equal(qu,q.ToArray());
        }
    }
}
