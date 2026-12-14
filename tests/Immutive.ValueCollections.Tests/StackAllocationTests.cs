using Xunit;

namespace Immutive.ValueCollections.Tests;

public sealed class StackAllocationTests
{
    [Fact]
    public void Pop_reuses_the_exact_previous_snapshot()
    {
        var empty = ValueStack<string?>.Empty;
        var a = empty.Push(null);
        var b = a.Push("value");
        Assert.Same(a, b.Pop());
        Assert.Same(empty, a.Pop());
        Assert.Equal(new string?[] { "value", null }, b.ToArray());
        Assert.Equal(ValueEquality.OrderedHash(b), b.GetHashCode());
        Assert.Throws<InvalidOperationException>(() => empty.Pop());
        Assert.Throws<InvalidOperationException>(() => empty.Peek());
        var copy = new ValueStack<string?>(b);
        Assert.Equal(copy, b);
        Assert.Same(a, copy.Pop());
    }

    [Fact]
    public void Enumerator_is_independent_and_checks_position()
    {
        ValueStack<int> stack = [1, 2];
        var a = stack.GetEnumerator();
        Assert.Throws<InvalidOperationException>(() => a.Current);
        Assert.True(a.MoveNext());
        var b = a;
        Assert.Equal(1, b.Current);
        Assert.True(a.MoveNext()); Assert.Equal(2, a.Current);
        Assert.Equal(1, b.Current); Assert.True(b.MoveNext()); Assert.Equal(2, b.Current);
        Assert.False(a.MoveNext()); Assert.Throws<InvalidOperationException>(() => a.Current);
        a.Reset(); Assert.True(a.MoveNext()); Assert.Equal(1, a.Current);
    }

    [Theory]
    [InlineData(13)]
    [InlineData(42)]
    [InlineData(8765)]
    public void Randomized_stack_operations_and_snapshots_match_reference(int seed)
    {
        var random = new Random(seed);
        var model = new Stack<int?>();
        var stack = ValueStack<int?>.Empty;
        for (int i = 0; i < 500; i++)
        {
            var old = stack; var previous = model.ToArray();
            if (model.Count == 0 || random.Next(3) != 0)
            {
                int? item = random.Next(5) == 0 ? null : random.Next(12);
                model.Push(item); stack = stack.Push(item);
                Assert.Same(old, stack.Pop());
            }
            else { Assert.Equal(model.Pop(), stack.Peek()); stack = stack.Pop(); }
            Assert.Equal(previous, old.ToArray());
            Assert.Equal(model.ToArray(), stack.ToArray());
            var b = new ValueStack<int?>(model);
            var c = new ValueStack<int?>(model.ToArray());
            Assert.True(stack.Equals(b) && b.Equals(c) && stack.Equals(c));
            Assert.Equal(ValueEquality.OrderedHash(stack), b.GetHashCode());
            Assert.Equal(stack.GetHashCode(), c.GetHashCode());
        }
    }
}
