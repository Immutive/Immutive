using System.Runtime.InteropServices;
#if NET10_0_OR_GREATER
using System.Text.Json;
#endif
using Xunit;

namespace Immutive.ValueCollections.Tests;

public class InteropTests
{
    [Fact]
    public async Task TrustedMemorySurvivesAwaitWithoutCopying()
    {
        var builder = new ValueLookupBuilder<int, int>();
        builder.AddRange(1, [3, 4]);
        var array = builder.Build()[1];
        var memory = array.UnsafeAsMemory();
        builder.Add(1, 5);
        await Task.Yield();
        Assert.Equal(4, memory.Span[1]);
        Assert.True(memory.Span.Overlaps(array.AsSpan()));
        Assert.False(memory.Span.Overlaps(builder.Build()[1].AsSpan()));
        Assert.True(MemoryMarshal.TryGetArray(memory, out var segment));
        Assert.Equal(2, segment.Count);
        long start = GC.GetAllocatedBytesForCurrentThread();
        int sum = 0;
        for (int i = 0; i < 1024; i++) sum += array.UnsafeAsMemory().Span[0];
        long delta = GC.GetAllocatedBytesForCurrentThread() - start;
        Assert.Equal(3072, sum);
        Assert.Equal(0L, delta);
    }

    [Fact]
    public void SpanIsBorrowedOnlyFromContiguousStorage()
    {
        IValueList<int> list = [1, 2];
        Assert.True(list.TryGetSpan(out var first));
        Assert.True(list.TryGetSpan(out var second));
        Assert.True(first.Overlaps(second));
        Assert.False(new ValueList<int>(list).TryGetSpan(out var none));
        Assert.True(none.IsEmpty);
        Assert.True(ValueArray<int>.Empty.TryGetSpan(out var empty));
        Assert.True(empty.IsEmpty);
        Assert.True(ValueArray<int>.Empty.UnsafeAsMemory().IsEmpty);
        long start = GC.GetAllocatedBytesForCurrentThread();
        int sum = 0;
        for (int i = 0; i < 1024; i++)
            if (list.TryGetSpan(out var span)) sum += span[1];
        long delta = GC.GetAllocatedBytesForCurrentThread() - start;
        Assert.Equal(2048, sum);
        Assert.Equal(0L, delta);
    }

#if NET10_0_OR_GREATER
    public class RejectAccess : System.Reflection.DispatchProxy
    {
        protected override object? Invoke(System.Reflection.MethodInfo? targetMethod, object?[]? args)
            => throw new InvalidOperationException();
    }

    [Fact]
    public void UnknownListDoesNotNeedToBeEnumerated()
    {
        var list = System.Reflection.DispatchProxy.Create<IValueList<int>, RejectAccess>();
        Assert.False(list.TryGetSpan(out var span));
        Assert.True(span.IsEmpty);
    }
#endif

    [Fact]
    public void ProjectionRunsOnceAndPreservesExplicitPolicy()
    {
        var policy = StringComparer.OrdinalIgnoreCase;
        IValueList<int> array = [1, 2, 3];
        foreach (var input in new IEnumerable<int>[] { array, new ValueList<int>(array), array.Where(x => x > 0) })
        {
            var calls = new List<int>();
            var result = input.SelectToValueArray(i => { calls.Add(i); return "a" + i; }, policy);
            Assert.Equal(array.ToArray(), calls);
            Assert.Same(policy, result.ElementComparer);
            Assert.True(result.Equals(new ValueArray<string>(["A1", "A2", "A3"], policy)));
        }
    }

    [Fact]
    public void OnlyTouchedGroupsAreCopied()
    {
        var builder = new ValueLookupBuilder<string, int>(StringComparer.OrdinalIgnoreCase);
        builder.AddRange("A", [1, 2]);
        builder.Add("B", 3);
        var first = builder.Build();
        builder.AddRange("missing", Array.Empty<int>());
        Assert.Same(first, builder.Build());
        builder.AddRange("a", [4, 5]);
        var second = builder.Build();
        Assert.Same(first["B"], second["b"]);
        Assert.Equal(new[] { 1, 2 }, first["A"]);
        Assert.Equal(new[] { 1, 2, 4, 5 }, second["A"]);
        Assert.Contains(second, g => g.Key == "A");
        var bag = new ValueMultiSetBuilder<int>();
        bag.AddRange(first["A"]);
        var old = bag.Build();
        bag.AddRange(second["A"]);
        Assert.Equal(1, old.CountOf(2));
        Assert.Equal(2, bag.Build().CountOf(2));
    }

#if NET10_0_OR_GREATER
    [Fact]
    public void JsonRoundTripsBothDeclaredTypesAndPolicyIdentity()
    {
        var policy = StringComparer.OrdinalIgnoreCase;
        var options = new JsonSerializerOptions()
            .AddValueLists<string>(policy).AddValueMultiSets<string>(policy)
            .AddValueLookups<string?, string>(policy, policy);
        T Round<T>(T value) => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value, options), options)!;
        var list = new ValueArray<string>(["a", "A"], policy);
        var bag = list.ToValueMultiSet();
        var lookup = list.ToValueLookup(x => x == "a" ? null : x, policy, policy);
        Assert.True(list.Equals(Round(list)));
        Assert.True(list.Equals(Round<IValueList<string>>(list)));
        Assert.True(list.Equals(Round(new ValueList<string>(list))));
        Assert.True(bag.Equals(Round(bag)));
        Assert.True(bag.Equals(Round<IValueMultiSet<string>>(bag)));
        Assert.True(lookup.Equals(Round(lookup)));
        Assert.True(lookup.Equals(Round<IValueLookup<string?, string>>(lookup)));
        Assert.Throws<JsonException>(() => JsonSerializer.Serialize(ValueArray<string>.Empty, options));
        Assert.Throws<JsonException>(() => JsonSerializer.Serialize(ValueMultiSet<string>.Empty, options));
        Assert.Throws<JsonException>(() => JsonSerializer.Serialize(ValueLookup<string?, string>.Empty, options));
        Assert.Null(JsonSerializer.Deserialize<IValueList<string>>("null", options));
    }

    [Fact]
    public void JsonRejectsMalformedPairsAndPreservesOrder()
    {
        var options = new JsonSerializerOptions().AddValueLookups<int, string?>();
        var groups = JsonSerializer.Deserialize<IValueLookup<int, string?>>("[[1,[null,\"a\",null]],[2,[\"b\"]]]", options)!;
        Assert.Equal(new string?[] { null, "a", null }, groups[1]);
        foreach (var invalid in new[] { "{}", "[[]]", "[[1]]", "[[1,null,2]]", "[null]", "[[1,[]]]", "[[1,[null]],[1,[null]]]", "[[1,[null],2]]" })
            Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<IValueLookup<int, string?>>(invalid, options));
    }

    [Fact]
    public void AReferenceKeyIsSerializedOncePerGroup()
    {
        var key = new byte[] { 1 };
        var values = new[] { 1, 2 }.ToValueLookup(_ => key);
        var options = new JsonSerializerOptions().AddValueLookups<byte[], int>();
        var round = JsonSerializer.Deserialize<ValueLookup<byte[], int>>(JsonSerializer.Serialize(values, options), options)!;
        Assert.Equal(new[] { 1, 2 }, Assert.Single(round).ToArray());
        Assert.False(round.Equals(values)); // byte[] uses reference equality.
    }
#endif

    [Fact]
    public void FailureKeepsOnlyTheSuccessfullyReadPrefix()
    {
        static IEnumerable<int> Input()
        {
            yield return 1;
            throw new FormatException();
        }
        var lookup = new ValueLookupBuilder<int, int>();
        var old = lookup.Build();
        var bag = new ValueMultiSetBuilder<int>();
        Assert.Throws<FormatException>(() => lookup.AddRange(0, Input()));
        Assert.Throws<FormatException>(() => bag.AddRange(Input()));
        Assert.Empty(old);
        Assert.Single(lookup.Build()[0]);
        Assert.Single(bag.Build());
    }
}
