using System.Collections;
using Xunit;

namespace Immutive.ValueCollections.Tests;

public sealed class BuilderInputFailureContractTests
{
    [Fact]
    public void Stack_builder_null_source_identifies_the_public_argument()
    {
        Assert.Throws<ArgumentNullException>("topFirst", () => new ValueStackBuilder<int>(topFirst: null!));
    }

    [Fact]
    public void Queue_builder_null_source_identifies_the_public_argument()
    {
        Assert.Throws<ArgumentNullException>("dequeueOrder", () => new ValueQueueBuilder<int>(dequeueOrder: null!));
    }

    [Theory]
    [InlineData(ValueListStorage.Persistent)]
    [InlineData(ValueListStorage.Array)]
    public void List_input_failure_precedes_edits_and_disposes_the_input(ValueListStorage storage)
    {
        foreach (bool insert in new[] { false, true })
        {
            int[] expected = [1, 2, 3];
            var builder = new ValueListBuilder<int>(expected, storage);
            var original = builder.Build();
            int hash = original.GetHashCode();
            var input = new FailingInput<int>(9);

            AssertInputFailure(input, () =>
            {
                if (insert) builder.InsertRange(1, input);
                else builder.AddRange(input);
            });

            Assert.Equal(expected.Length, builder.Count);
            Assert.Equal(expected, builder.ToArray());
            var afterFailure = builder.Build();
            Assert.Equal(expected, afterFailure.ToArray());
            Assert.Equal(hash, afterFailure.GetHashCode());
            // The builder remains usable, and both snapshots must still retain the original contents.
            builder.Add(4);
            Assert.Equal(new[] { 1, 2, 3, 4 }, builder.ToArray());
            Assert.Equal(expected, original.ToArray());
            Assert.Equal(expected, afterFailure.ToArray());
            Assert.Equal(hash, original.GetHashCode());
            Assert.Equal(hash, afterFailure.GetHashCode());
        }
    }

    [Theory]
    [InlineData(ValueDictionaryStorage.PersistentHash)]
    [InlineData(ValueDictionaryStorage.Hash)]
    [InlineData(ValueDictionaryStorage.Sorted)]
    [InlineData(ValueDictionaryStorage.SortedArray)]
    [InlineData(ValueDictionaryStorage.Frozen)]
    public void Dictionary_input_failure_precedes_edits_and_disposes_the_input(ValueDictionaryStorage storage)
    {
        var policy = StringComparer.OrdinalIgnoreCase;
        foreach (string operation in new[] { "AddRange", "SetItems", "RemoveRange" })
        {
            var builder = new ValueDictionaryBuilder<string, int>([new("A", 1), new("b", 2)], storage,
                keyComparer: policy,
                orderingComparer: storage is ValueDictionaryStorage.Sorted or ValueDictionaryStorage.SortedArray ? policy : null);
            var original = builder.Build();
            var expected = builder.ToArray();
            int hash = original.GetHashCode();

            if (operation == "RemoveRange")
            {
                var input = new FailingInput<string>("a");
                AssertInputFailure(input, () => builder.RemoveRange(input));
            }
            else
            {
                // The first pair changes content for both operations if the input is applied eagerly.
                var first = operation == "AddRange" ? new KeyValuePair<string, int>("c", 3) : new("a", 99);
                var input = new FailingInput<KeyValuePair<string, int>>(first);
                AssertInputFailure(input, () =>
                {
                    if (operation == "AddRange") builder.AddRange(input);
                    else builder.SetItems(input);
                });
            }

            Assert.Equal(expected.Length, builder.Count);
            Assert.Equal(expected, builder.ToArray());
            Assert.Equal(1, builder["a"]);
            Assert.Equal(2, builder["B"]);
            var afterFailure = builder.Build();
            Assert.Equal(expected.Length, afterFailure.Count);
            Assert.Equal(1, afterFailure["a"]);
            Assert.Equal(2, afterFailure["B"]);
            Assert.Equal(hash, afterFailure.GetHashCode());
            builder.Add("later", 4);
            Assert.Equal(3, builder.Count);
            Assert.Equal(4, builder["LATER"]);
            foreach (var snapshot in new[] { original, afterFailure })
            {
                Assert.Equal(expected.Length, snapshot.Count);
                Assert.Equal(1, snapshot["a"]);
                Assert.Equal(2, snapshot["B"]);
                Assert.False(snapshot.ContainsKey("later"));
                Assert.Equal(hash, snapshot.GetHashCode());
            }
        }
    }

    [Theory]
    [InlineData(ValueSetStorage.PersistentHash)]
    [InlineData(ValueSetStorage.Hash)]
    [InlineData(ValueSetStorage.Sorted)]
    [InlineData(ValueSetStorage.Frozen)]
    public void Set_input_failure_precedes_edits_and_disposes_the_input(ValueSetStorage storage)
    {
        var policy = StringComparer.OrdinalIgnoreCase;
        foreach (string operation in new[] { "UnionWith", "IntersectWith", "ExceptWith", "SymmetricExceptWith" })
        {
            string[] expected = ["A", "b", "C"];
            var builder = new ValueSetBuilder<string>(expected, storage, policy,
                storage == ValueSetStorage.Sorted ? policy : null);
            var original = builder.Build();
            int hash = original.GetHashCode();
            var input = new FailingInput<string>(operation is "UnionWith" or "SymmetricExceptWith" ? "new" : "a");

            AssertInputFailure(input, () =>
            {
                switch (operation)
                {
                    case "UnionWith": builder.UnionWith(input); break;
                    case "IntersectWith": builder.IntersectWith(input); break;
                    case "ExceptWith": builder.ExceptWith(input); break;
                    case "SymmetricExceptWith": builder.SymmetricExceptWith(input); break;
                    default: throw new InvalidOperationException(operation);
                }
            });

            Assert.Equal(expected.Length, builder.Count);
            Assert.True(new HashSet<string>(builder, policy).SetEquals(expected));
            var afterFailure = builder.Build();
            Assert.Equal(expected.Length, afterFailure.Count);
            Assert.True(new HashSet<string>(afterFailure, policy).SetEquals(expected));
            Assert.Equal(hash, afterFailure.GetHashCode());
            Assert.True(builder.Add("later"));
            Assert.Equal(4, builder.Count);
            foreach (var snapshot in new[] { original, afterFailure })
            {
                Assert.Equal(expected.Length, snapshot.Count);
                Assert.True(new HashSet<string>(snapshot, policy).SetEquals(expected));
                Assert.Equal(hash, snapshot.GetHashCode());
            }
        }
    }

    private static void AssertInputFailure<T>(FailingInput<T> input, Action operation)
    {
        Assert.Same(input.Failure, Assert.Throws<InvalidOperationException>(operation));
        Assert.Equal(1, input.EnumerationCount);
        Assert.Equal(1, input.YieldCount);
        Assert.Equal(1, input.DisposalCount);
    }

    // Count Dispose calls explicitly: an iterator finally block can also run during a throwing MoveNext.
    private sealed class FailingInput<T>(T first) : IEnumerable<T>
    {
        private T First { get; } = first;
        public InvalidOperationException Failure { get; } = new("Input enumeration failed after its first element.");
        public int EnumerationCount { get; private set; }
        public int YieldCount { get; private set; }
        public int DisposalCount { get; private set; }

        public IEnumerator<T> GetEnumerator()
        {
            EnumerationCount++;
            return new Enumerator(this);
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        private sealed class Enumerator(FailingInput<T> owner) : IEnumerator<T>
        {
            private bool yielded;
            public T Current => owner.First;
            object IEnumerator.Current => Current!;
            public bool MoveNext()
            {
                if (yielded) throw owner.Failure;
                yielded = true;
                owner.YieldCount++;
                return true;
            }

            public void Reset() => throw new NotSupportedException();
            public void Dispose() => owner.DisposalCount++;
        }
    }
}
