using Xunit;
namespace Immutive.ValueCollections.Tests;

public sealed class CollisionAndConcurrencyTests
{
    private sealed class CollisionComparer : IEqualityComparer<string?>
    {
        public bool Equals(string? a,string? b)=>StringComparer.OrdinalIgnoreCase.Equals(a,b);
        public int GetHashCode(string? value)=>0;
    }
    [Fact]
    public void Collisions_null_and_distinct_policy_instances_do_not_break_equivalence()
    {
        var policy=new CollisionComparer();
        IValueSet<string?>[] values=[
            new ValueSet<string?>(["a",null,"B"],policy),
            new ValueHashSet<string?>(["A","b",null],policy),
            new ValueFrozenSet<string?>(["B","A",null],policy)
        ];
        foreach(var a in values)
        {
            foreach(var b in values){Assert.True(a.Equals(b));Assert.True(b.Equals(a));Assert.Equal(a.GetHashCode(),b.GetHashCode());}
            Assert.False(a.Equals(new ValueSet<string?>(a,new CollisionComparer())));
            var before=a.ToBuilder();var snap=before.Build();before.Remove(null);Assert.True(snap.Contains(null));Assert.False(before.Build().Contains(null));
            int hash=a.GetHashCode();Parallel.For(0,64,_=>Assert.Equal(hash,a.GetHashCode()));
        }
    }
    [Theory]
    [InlineData(21)]
    [InlineData(49)]
    public void Ordered_map_random_operations_preserve_positions_and_snapshots(int seed)
    {
        var r=new Random(seed);var policy=StringComparer.OrdinalIgnoreCase;
        var model=new List<KeyValuePair<string,int>>();
        var map=new ValueOrderedDictionary<string,int>([],policy);
        for(int i=0;i<250;i++)
        {
            string key="key"+r.Next(20);int index=model.FindIndex(p=>policy.Equals(p.Key,key));var old=map;var previous=model.ToArray();
            switch(r.Next(4))
            {
                case 0 when index<0:
                    int at=r.Next(model.Count+1);model.Insert(at,new(key,i));map=map.Insert(at,key,i);break;
                case 1:
                    if(index>=0){model[index]=new(model[index].Key,i);map=map.SetItem(key.ToUpperInvariant(),i);}
                    else{model.Add(new(key,i));map=map.SetItem(key,i);}break;
                case 2:
                    if(index>=0)model.RemoveAt(index);map=map.Remove(key.ToUpperInvariant());break;
                case 3 when model.Count>0:
                    int at2=r.Next(model.Count);model.RemoveAt(at2);map=map.RemoveAt(at2);break;
            }
            Assert.Equal(model.Count,map.Count);
            for(int n=0;n<model.Count;n++){var p=map.GetAt(n);Assert.True(policy.Equals(model[n].Key,p.Key));Assert.Equal(model[n].Value,p.Value);}
            Assert.Equal(previous.Length,old.Count);
            for(int n=0;n<previous.Length;n++){var p=old.GetAt(n);Assert.True(policy.Equals(previous[n].Key,p.Key));Assert.Equal(previous[n].Value,p.Value);}
            var equivalent=new ValueOrderedDictionary<string,int>(model.Select(p=>new KeyValuePair<string,int>(p.Key.ToUpperInvariant(),p.Value)),policy);
            Assert.Equal(map,equivalent);Assert.Equal(map.GetHashCode(),equivalent.GetHashCode());
        }
    }
}
