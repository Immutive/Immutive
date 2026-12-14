using System.Collections.Immutable;
using Immutive.ValueCollections;
using Xunit;

namespace Immutive.ValueCollections.Tests;

public sealed class EqualityTests
{
    private sealed record Snapshot(IValueList<int> List, IValueStack<string> Path,
        IValueDictionary<string, IValueSet<int>> Map);

    [Fact]
    public void Array_and_list_share_one_equality_domain()
    {
        IValueList<int> a = new ValueArray<int>(new[] { 1, 2, 1 });
        IValueList<int> b = new ValueList<int>(new[] { 1, 2, 1 });
        Assert.True(a.Equals(b));
        Assert.True(b.Equals(a));
        Assert.True(object.Equals(a, b));
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
        Assert.Contains(b, new HashSet<IValueList<int>> { a });
        Assert.False(a.Equals(new ValueList<int>(new[] { 1, 1, 2 })));
        Assert.False(object.Equals(a, new[] { 1, 2, 1 }));
        Assert.False(object.Equals(a, new ValueStack<int>(new[] { 1, 2, 1 })));
        Assert.Equal(a, b.Add(9).RemoveAt(3));
        Assert.Equal(new[] { 1, 7, 2, 1 }, a.Insert(1, 7));
        Assert.Equal(new[] { 1, 8, 1 }, b.SetItem(1, 8));
    }

    [Fact]
    public void Stack_and_queue_are_persistent_and_ordered()
    {
        IValueStack<int> stack = ValueStack<int>.Empty.Push(1).Push(2);
        Assert.Equal(2, stack.Count);
        Assert.Equal(2, stack.Peek());
        Assert.Equal(new[] { 2, 1 }, stack.ToArray());
        Assert.True(stack.Equals(new ValueStack<int>(new[] { 2, 1 })));
        Assert.Equal(new[] { 1 }, stack.Pop().ToArray());
        Assert.Equal(2, stack.Count);
        IValueQueue<int> queue = ValueQueue<int>.Empty.Enqueue(1).Enqueue(2);
        Assert.Equal(1, queue.Peek());
        Assert.Equal(new[] { 1, 2 }, queue.ToArray());
        Assert.Equal(new[] { 2 }, queue.Dequeue().ToArray());
        Assert.Equal(2, queue.Count);
        Assert.False(object.Equals(stack, queue));
        Assert.Throws<InvalidOperationException>(() => ValueStack<int>.Empty.Pop());
        Assert.Throws<InvalidOperationException>(() => ValueQueue<int>.Empty.Dequeue());
    }

    [Fact]
    public void Sets_ignore_order_and_duplicates()
    {
        IValueSet<string?> a = new ValueSet<string?>(new string?[] { "a", "b", null, "a" });
        IValueSet<string?> b = new ValueSet<string?>(new string?[] { null, "b", "a" });
        Assert.Equal(a, b);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
        Assert.Equal(3, a.Count);
        Assert.Equal(a, a.Union(new[] { "a" }));
        Assert.Equal(new ValueSet<string?>(new[] { "a" }), a.Intersect(new[] { "a" }));
        Assert.Equal(2, a.Except(new[] { "a" }).Count);
        Assert.Equal(new ValueSet<string?>(new[] { "b", "c", null }), a.SymmetricExcept(new[] { "a", "c" }));
        Assert.Equal(3, a.Count);
        Assert.False(new ValueSet<string>(new[] { "A" }).Contains("a"));
    }

    [Fact]
    public void Maps_ignore_order_but_preserve_associations()
    {
        var a = ValueDictionary<string, int?>.Empty.Add("a", 1).Add("b", null);
        var b = ValueDictionary<string, int?>.Empty.Add("b", null).Add("a", 1);
        Assert.Equal(a, b);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
        Assert.True(a == b);
        Assert.NotEqual(a, a.SetItem("a", 2));
        Assert.Equal(1, a["a"]);
        Assert.True(a.TryGetValue("b", out var value));
        Assert.Null(value);
        Assert.False(a.TryGetValue("B", out _));
        Assert.Single(a.Remove("a"));
        Assert.Equal(2, a.Count);
    }

    [Fact]
    public void Nested_collections_give_records_value_equality()
    {
        Snapshot a = new(new ValueArray<int>(new[] { 1, 2 }),
            new ValueStack<string>(new[] { "leaf", "root" }),
            ValueDictionary<string, IValueSet<int>>.Empty.Add("x", new ValueSet<int>(new[] { 3, 4 })));
        Snapshot b = new(new ValueList<int>(new[] { 1, 2 }),
            ValueStack<string>.Empty.Push("root").Push("leaf"),
            ValueDictionary<string, IValueSet<int>>.Empty.Add("x", new ValueSet<int>(new[] { 4, 3 })));
        Assert.Equal(a, b);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
        Assert.Contains(b, new HashSet<Snapshot> { a });
        Assert.NotEqual(a, b with { Path = b.Path.Push("other") });
    }

    [Fact]
    public void External_mutable_sources_are_snapshotted()
    {
        var input = new List<int> { 1, 2 };
        var array = new ValueArray<int>(input);
        var list = new ValueList<int>(input);
        var stack = new ValueStack<int>(input);
        var queue = new ValueQueue<int>(input);
        var set = new ValueSet<int>(input);
        input.Add(3);
        Assert.Equal(2, array.Count);
        Assert.Equal(2, list.Count);
        Assert.Equal(2, stack.Count);
        Assert.Equal(2, queue.Count);
        Assert.Equal(2, set.Count);
    }

    [Fact]
    public void Empty_and_null_are_distinct_and_empty_instances_hash_equally()
    {
        Assert.True(ValueArray<int>.Empty.Equals((IValueList<int>)ValueList<int>.Empty));
        Assert.Equal(ValueArray<int>.Empty.GetHashCode(), ValueList<int>.Empty.GetHashCode());
        Assert.Null((ValueList<int>?)null);
        Assert.False(ValueList<int>.Empty.Equals((IValueList<int>?)null));
        Assert.Equal(ValueStack<int>.Empty, new ValueStack<int>(Array.Empty<int>()));
        Assert.Equal(ValueQueue<int>.Empty, new ValueQueue<int>(Array.Empty<int>()));
        Assert.Equal(ValueSet<int>.Empty, new ValueSet<int>(Array.Empty<int>()));
        Assert.Equal(ValueDictionary<int, int>.Empty, new ValueDictionary<int, int>(Array.Empty<KeyValuePair<int,int>>()));
    }

    [Fact]
    public void Every_value_equality_interface_accepts_null_and_returns_false()
    {
        Assert.False(((IValueList<int>)ValueArray<int>.Empty).Equals(null));
        Assert.False(((IValueStack<int>)ValueStack<int>.Empty).Equals(null));
        Assert.False(((IValueQueue<int>)ValueQueue<int>.Empty).Equals(null));
        Assert.False(((IValueSet<int>)ValueSet<int>.Empty).Equals(null));
        Assert.False(((IValueDictionary<int, int>)ValueDictionary<int, int>.Empty).Equals(null));
        Assert.False(((IValueOrderedDictionary<int, int>)ValueOrderedDictionary<int, int>.Empty).Equals(null));
        Assert.False(((IValueDeque<int>)ValueDeque<int>.Empty).Equals(null));
        Assert.False(((IValueMultiMap<int, int>)ValueMultiMap<int, int>.Empty).Equals(null));
        Assert.False(((IValuePriorityQueue<int, int>)ValuePriorityQueue<int, int>.Empty).Equals(null));
    }

    [Fact]
    public void Randomized_equal_sets_and_maps_have_identical_hashes()
    {
        var rng = new Random(314159);
        for (int i = 0; i < 100; i++)
        {
            var values = Enumerable.Range(0, 30).Select(_ => rng.Next(20)).ToArray();
            var reversed = Enumerable.Reverse(values).ToArray();
            var a = new ValueSet<int>(values);
            var b = new ValueSet<int>(reversed);
            Assert.Equal(a, b);
            Assert.Equal(a.GetHashCode(), b.GetHashCode());
            var pairs = values.Distinct().Select(x => new KeyValuePair<int, int>(x, x*x)).ToArray();
            var x = new ValueDictionary<int, int>(pairs);
            var y = new ValueDictionary<int, int>(Enumerable.Reverse(pairs));
            Assert.Equal(x, y);
            Assert.Equal(x.GetHashCode(), y.GetHashCode());
        }
    }
}
