using Xunit;

namespace Immutive.ValueCollections.Tests;

public sealed class VariantAndBuilderTests
{
    private static KeyValuePair<int, string>[] Pairs => [new(3,"c"), new(1,"a"), new(2,"b")];

    [Fact]
    public void All_unordered_map_variants_are_equal_in_both_directions()
    {
        IValueDictionary<int, string>[] maps =
        [
            Pairs.ToValueDictionary(), Enumerable.Reverse(Pairs).ToValueHashDictionary(), Pairs.ToValueSortedDictionary(),
            Pairs.ToValueSortedArrayDictionary(), Pairs.ToValueFrozenDictionary()
        ];
        foreach (var a in maps)
        foreach (var b in maps)
        {
            Assert.True(a.Equals(b)); Assert.True(object.Equals(a,b));
            Assert.Equal(a.GetHashCode(), b.GetHashCode());
            Assert.Contains(b, new HashSet<IValueDictionary<int,string>> { a });
            Assert.Equal("b", a[2]); Assert.False(a.ContainsKey(0));
            Assert.Equal("z", a.SetItem(2,"z")[2]); Assert.Equal("b", a[2]);
            Assert.Equal(2, a.Remove(2).Count); Assert.Equal(4, a.Add(4,"d").Count);
        }
        Assert.Equal(new[] { 1, 2, 3 }, maps[2].Keys);
        Assert.Equal(new[] { 1, 2, 3 }, maps[3].Keys);
    }

    [Fact]
    public void All_set_variants_are_equal_in_both_directions()
    {
        IValueSet<int>[] sets = [new[] { 3,1,2,3 }.ToValueSet(), new[] { 1,2,3 }.ToValueHashSet(),
            new[] { 3,2,1 }.ToValueSortedSet(), new[] { 2,1,3 }.ToValueFrozenSet()];
        foreach (var a in sets)
        foreach (var b in sets)
        {
            Assert.True(a.Equals(b)); Assert.Equal(a.GetHashCode(), b.GetHashCode());
            Assert.Equal(3, a.Count); Assert.False(a.Contains(4));
            Assert.True(a.Union(new[] { 4 }).SetEquals(new[] {1,2,3,4}));
            Assert.True(a.Except(new[] { 2 }).SetEquals(new[] {1,3}));
            Assert.True(a.Intersect(new[] { 2,4 }).SetEquals(new[] {2}));
            Assert.True(a.SymmetricExcept(new[] { 2,4 }).SetEquals(new[] {1,3,4}));
        }
        Assert.Equal(new[] { 1,2,3 }, sets[2]);
    }

    [Fact]
    public void Ordered_dictionary_keeps_order_as_value()
    {
        var a = Pairs.ToValueOrderedDictionary();
        var b = Enumerable.Reverse(Pairs).ToValueOrderedDictionary();
        Assert.False(a.Equals(b));
        Assert.False(object.Equals(a, Pairs.ToValueDictionary()));
        Assert.Equal(Pairs, a.ToArray());
        Assert.Equal(new KeyValuePair<int,string>(1,"a"), a.GetAt(1));
        Assert.Equal(new[] {3,4,1,2}, a.Insert(1,4,"d").Keys);
        Assert.Equal(new[] {3,2}, a.RemoveAt(1).Keys);
        Assert.Equal(new[] {3,1,2}, a.SetItem(1,"x").Keys);
        var equal = Pairs.ToValueOrderedDictionary();
        Assert.Equal(a, equal); Assert.Equal(a.GetHashCode(), equal.GetHashCode());
    }

    [Fact]
    public void Builders_preserve_storage_and_isolate_snapshots()
    {
        foreach (var storage in ((ValueDictionaryStorage[])Enum.GetValues(typeof(ValueDictionaryStorage))))
        {
            var builder = new ValueDictionaryBuilder<int,string>(Pairs, storage);
            var a = builder.Build(); var hash = a.GetHashCode();
            builder[1] = "changed"; builder.Add(4,"d");
            var b = builder.Build();
            Assert.Equal("a", a[1]); Assert.Equal(hash, a.GetHashCode());
            Assert.Equal("changed", b[1]); Assert.Equal(4, b.Count);
            Assert.Equal(storage, a.ToBuilder().Storage);
            Assert.Equal(b.GetType(), a.SetItems(new[] { new KeyValuePair<int,string>(4,"d") }).GetType());
        }
        foreach (var storage in ((ValueSetStorage[])Enum.GetValues(typeof(ValueSetStorage))))
        {
            var builder = new ValueSetBuilder<int>(new[] {1,2}, storage);
            var a = builder.Build(); builder.Add(3); var b = builder.Build();
            Assert.False(a.Contains(3)); Assert.True(b.Contains(3)); Assert.Equal(storage, a.ToBuilder().Storage);
        }
        var list = new ValueListBuilder<int>(new[] {1,2}, ValueListStorage.Array);
        var old = list.Build(); list[0] = 9; list.Add(3);
        Assert.Equal(new[] {1,2}, old); Assert.Equal(new[] {9,2,3}, list.Build());
        var stack = new ValueStackBuilder<int>(new[] {2,1}); var s = stack.Build(); stack.Pop();
        Assert.Equal(new[] {2,1}, s); Assert.Equal(new[] {1}, stack.Build());
        var queue = new ValueQueueBuilder<int>(new[] {1,2}); var q = queue.Build(); queue.Dequeue();
        Assert.Equal(new[] {1,2}, q); Assert.Equal(new[] {2}, queue.Build());
        var ordered = Pairs.ToValueOrderedDictionary().ToBuilder(); var o = ordered.Build();
        ordered.Insert(0, 4, "d"); Assert.Equal(new[] {3,1,2}, o.Keys);
        Assert.Equal(new[] {4,3,1,2}, ordered.Build().Keys);
    }

    [Fact]
    public void Persistent_builders_freeze_multiple_independent_snapshots()
    {
        IValueList<int> originalList = Enumerable.Range(0,100).ToValueList();
        var l = originalList.ToBuilder(); l.InsertRange(0,new[] {-2,-1}); l.RemoveRange(2,2);
        var firstList = l.Build(); l.RemoveAll(x => x < 0);
        Assert.Equal(0, originalList[0]); Assert.Equal(-2, firstList[0]); Assert.Equal(2, l.Build()[0]);
        var originalSet = Enumerable.Range(0,100).ToValueSet();
        var s = originalSet.ToBuilder(); s.Add(100); var firstSet = s.Build(); s.RemoveWhere(x => x >= 99);
        Assert.True(firstSet.Contains(100)); Assert.False(originalSet.Contains(100)); Assert.False(s.Build().Contains(99));
        var originalMap = Pairs.ToValueDictionary();
        var m = originalMap.ToBuilder(); m[1] = "first"; var firstMap = m.Build(); m[1] = "second";
        Assert.Equal("a", originalMap[1]); Assert.Equal("first", firstMap[1]); Assert.Equal("second", m.Build()[1]);
    }

    [Fact]
    public void Extensions_are_nonmutating_and_use_expected_order()
    {
        IValueList<int> a = new[] {1,2}.ToValueArray();
        Assert.IsType<ValueArray<int>>(a.AddRange(new[] {3,4}));
        Assert.Equal(new[] {1,9,8,2}, a.InsertRange(1,new[] {9,8}));
        Assert.Equal(new[] {1}, a.RemoveRange(1,1));
        Assert.Equal(new[] {2}, a.Remove(1));
        Assert.Throws<ArgumentOutOfRangeException>(() => a.RemoveRange(2,1));
        var m = Pairs.ToValueHashDictionary();
        var x = m.GetOrAdd(4, _ => "d", out var added);
        Assert.Equal("d", added); Assert.Equal(4, x.Count); Assert.Equal(3, m.Count);
        Assert.Same(x, x.GetOrAdd(4,_ => throw new Exception(),out _));
        Assert.Equal("a!", x.Update(1,v => v+"!")[1]);
        Assert.Equal(2, x.RemoveRange(new[] {1,2}).Count);
        var stack = ValueStack<int>.Empty.PushRange(new[] {1,2,3});
        Assert.True(stack.TryPop(out int top, out var remainder)); Assert.Equal(3, top);
        Assert.Equal(new[] {2,1}, remainder); Assert.Equal(3, stack.Count);
        Assert.False(ValueStack<int>.Empty.TryPop(out _,out _));
        var queue = ValueQueue<int>.Empty.EnqueueRange(new[] {1,2,3});
        Assert.True(queue.TryDequeue(out int front,out var rest)); Assert.Equal(1,front);
        Assert.Equal(new[] {2,3},rest);
        Assert.True(Pairs.ToValueDictionary().Equals(new[] { "a","b","c" }.ToValueDictionary(v => v[0]-'a'+1, v => v)));
    }

    private sealed record CollidingOrder(int Id) : IComparable<CollidingOrder>
    { public int CompareTo(CollidingOrder? other) => 0; }

    [Fact]
    public void Sorted_storage_detects_incompatible_ordering_and_uses_ordinal_strings()
    {
        var a = new CollidingOrder(1); var b = new CollidingOrder(2);
        var s = new ValueSortedSet<CollidingOrder>(new[] {a});
        Assert.False(s.Contains(b)); Assert.Throws<ArgumentException>(() => s.Add(b));
        var d = ValueSortedDictionary<CollidingOrder,int>.Empty.Add(a,1);
        Assert.False(d.ContainsKey(b)); Assert.Throws<ArgumentException>(() => d.SetItem(b,2));
        var db = d.ToBuilder(); Assert.False(db.ContainsKey(b)); Assert.False(db.Remove(b));
        Assert.Throws<ArgumentException>(() => db[b] = 2);
        var sb = s.ToBuilder(); bool containsCollision = sb.Contains(b); Assert.False(containsCollision); Assert.False(sb.Remove(b));
        Assert.Throws<ArgumentException>(() => sb.Add(b));
        var ar = ValueSortedArrayDictionary<CollidingOrder,int>.Empty.Add(a,1);
        Assert.False(ar.ContainsKey(b)); Assert.Throws<ArgumentException>(() => ar.Add(b,2));
        Assert.Equal(new[] {"A","a"}, new[] {"a","A"}.ToValueSortedSet());
    }

    [Fact]
    public void Concurrent_hash_reads_are_stable_and_stack_shared_tail_matches_independent_value()
    {
        var set = Enumerable.Range(0,100).ToValueFrozenSet();
        var expected = new ValueHashSet<int>(set).GetHashCode();
        Parallel.For(0,100,_ => Assert.Equal(expected,set.GetHashCode()));
        var tail = Enumerable.Range(0,100).ToValueStack();
        var a = tail.Push(-1); var b = tail.Push(-1);
        Assert.Equal(a,b); Assert.Equal(a,new ValueStack<int>(a));
        Assert.Equal(a.GetHashCode(),b.GetHashCode());
    }
}
