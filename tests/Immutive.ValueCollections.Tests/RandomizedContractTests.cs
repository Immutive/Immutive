using Xunit;

namespace Immutive.ValueCollections.Tests;

public sealed class RandomizedContractTests
{
    [Theory]
    [InlineData(42)]
    [InlineData(8675309)]
    [InlineData(314159)]
    public void Dictionary_variants_follow_reference_and_preserve_snapshots(int seed)
    {
        var random = new Random(seed);
        var model = new Dictionary<int,int>();
        var maps = ((ValueDictionaryStorage[])Enum.GetValues(typeof(ValueDictionaryStorage)))
            .Select(storage => new ValueDictionaryBuilder<int,int>(storage).Build()).ToArray();
        for (int step=0;step<240;step++)
        {
            int key=random.Next(32), value=random.Next(100);
            var previous=maps.ToArray(); var old=new Dictionary<int,int>(model);
            if(random.Next(3)==0) { model.Remove(key); for(int j=0;j<maps.Length;j++) maps[j]=maps[j].Remove(key); }
            else { model[key]=value; for(int j=0;j<maps.Length;j++) maps[j]=maps[j].SetItem(key,value); }
            foreach(var m in maps)
            {
                Assert.Equal(model.Count,m.Count);
                foreach(var (k,v) in model) Assert.Equal(v,m[k]);
                foreach(var n in maps) { Assert.True(m.Equals(n)); Assert.True(n.Equals(m)); Assert.Equal(m.GetHashCode(),n.GetHashCode()); }
            }
            foreach(var m in previous) { Assert.Equal(old.Count,m.Count); foreach(var (k,v) in old) Assert.Equal(v,m[k]); }
        }
    }

    [Theory]
    [InlineData(42)]
    [InlineData(314159)]
    public void Set_variants_follow_reference(int seed)
    {
        var random=new Random(seed); var model=new HashSet<int>();
        var sets=((ValueSetStorage[])Enum.GetValues(typeof(ValueSetStorage))).Select(s=>new ValueSetBuilder<int>(s).Build()).ToArray();
        for(int step=0;step<200;step++)
        {
            int[] other=Enumerable.Range(0,random.Next(1,8)).Select(_=>random.Next(40)).ToArray();
            int op=random.Next(4); var old=new HashSet<int>(model); var previous=sets.ToArray();
            switch(op) { case 0:model.UnionWith(other);break;case 1:model.ExceptWith(other);break;case 2:model.IntersectWith(other);break;default:model.SymmetricExceptWith(other);break; }
            for(int j=0;j<sets.Length;j++) sets[j]=op switch {0=>sets[j].Union(other),1=>sets[j].Except(other),2=>sets[j].Intersect(other),_=>sets[j].SymmetricExcept(other)};
            foreach(var a in sets) { Assert.True(a.SetEquals(model)); foreach(var b in sets) { Assert.True(a.Equals(b)); Assert.Equal(a.GetHashCode(),b.GetHashCode()); } }
            foreach(var s in previous) Assert.True(s.SetEquals(old));
        }
    }

    [Fact]
    public void List_variants_follow_reference()
    {
        var random=new Random(1234); var model=new List<int>(); IValueList<int> a=ValueArray<int>.Empty,b=ValueList<int>.Empty;
        for(int step=0;step<400;step++)
        {
            int op=random.Next(3),v=random.Next(100);
            if(model.Count==0||op==0) { int i=random.Next(model.Count+1); model.Insert(i,v); a=a.Insert(i,v);b=b.Insert(i,v); }
            else if(op==1) {int i=random.Next(model.Count);model.RemoveAt(i);a=a.RemoveAt(i);b=b.RemoveAt(i);}
            else {int i=random.Next(model.Count);model[i]=v;a=a.SetItem(i,v);b=b.SetItem(i,v);}
            Assert.Equal(model,a.ToArray());Assert.Equal(model,b.ToArray());Assert.True(a.Equals(b));Assert.True(b.Equals(a));Assert.Equal(a.GetHashCode(),b.GetHashCode());
        }
    }
}
