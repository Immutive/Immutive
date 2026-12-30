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

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Copy_of_hashed_stack_preserves_count_comparer_and_shared_tail(bool empty)
    {
        string?[] items = empty ? [] : ["top", null];
        var comparer = StringComparer.OrdinalIgnoreCase;
        var source = new ValueStack<string?>(items, comparer);
        int expected = ValueEquality.OrderedHash(source);
        Assert.Equal(expected, source.GetHashCode());

        var copy = new ValueStack<string?>(source);
        Assert.Equal(source, copy);
        if (!empty) Assert.Same(source.Pop(), copy.Pop());
        foreach (var stack in new[] { source, copy })
        {
            Assert.Same(comparer, stack.ElementComparer);
            Assert.Equal(expected, stack.GetHashCode());
            Assert.Equal(items.Length, stack.Count);
            Assert.Equal(empty, stack.IsEmpty);
            var pushed = stack.Push("new");
            Assert.Equal(items.Length + 1, pushed.Count);
            Assert.Equal(ValueEquality.OrderedHash(pushed), pushed.GetHashCode());
            Assert.Same(stack, pushed.Pop());
        }
    }

    [Fact]
    public void Failed_first_hash_can_be_retried_and_only_success_is_cached()
    {
        int calls = 0;
        var comparer = new HashProbe(value => ++calls == 1 ? throw new InvalidOperationException() : value);
        var stack = new ValueStack<int>([7], comparer);

        Assert.Throws<InvalidOperationException>(() => stack.GetHashCode());
        Assert.Equal(7, stack.Peek());
        int hash = stack.GetHashCode();
        Assert.Equal(2, calls);
        Assert.Equal(hash, stack.GetHashCode());
        Assert.Equal(2, calls);
        Assert.Equal(ValueEquality.OrderedHash(stack), hash);
    }

    [Fact]
    public async Task Copy_during_first_hash_has_complete_contents_and_an_independent_hash()
    {
        var started = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var resume = new ManualResetEventSlim();
        var timeout = TimeSpan.FromSeconds(10);
        var comparer = new HashProbe(value =>
        {
            if (started.TrySetResult(true) && !resume.Wait(timeout)) throw new TimeoutException();
            return value;
        });
        var source = new ValueStack<int>([3, 4], comparer);
        var hashing = Task.Run(source.GetHashCode);
        int expected, actual;
        try
        {
            Assert.Same(started.Task, await Task.WhenAny(started.Task, Task.Delay(timeout)));
            var copy = new ValueStack<int>(source);
            Assert.Equal(2, copy.Count);
            Assert.Same(source.Pop(), copy.Pop());
            expected = ValueEquality.OrderedHash(source);
            Assert.Equal(expected, copy.GetHashCode());
        }
        finally
        {
            resume.Set();
            actual = await hashing;
        }
        Assert.Equal(expected, actual);
    }

    private sealed class HashProbe(Func<int, int> getHash) : IEqualityComparer<int>
    {
        public bool Equals(int x, int y) => x == y;
        public int GetHashCode(int value) => getHash(value);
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
