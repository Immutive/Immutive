using Xunit;

namespace Immutive.ValueCollections.Tests;

public sealed class MoveBoundaryTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void Move_resets_inputs_and_preserves_explicit_comparers(int count)
    {
        var policy = StringComparer.OrdinalIgnoreCase;
        var array = Enumerable.Range(0, count).Select(i => $"item{i}").ToArray();
        var set = new HashSet<string>(array, policy);
        var map = array.ToDictionary(x => x, x => x, policy);

        var moved = ValueArray<string>.UnsafeMoveFrom(ref array, policy);
        Assert.Empty(array);
        Assert.Equal(count, moved.Count);
        Assert.Same(policy, moved.ElementComparer);

        var movedSet = ValueHashSet<string>.UnsafeMoveFrom(ref set);
        Assert.Empty(set);
        Assert.Equal(count, movedSet.Count);
        Assert.Same(policy, set.Comparer);
        Assert.Same(policy, movedSet.ElementComparer);

        var movedMap = ValueHashDictionary<string, string>.UnsafeMoveFrom(ref map, policy);
        Assert.Empty(map);
        Assert.Equal(count, movedMap.Count);
        Assert.Same(policy, map.Comparer);
        Assert.Same(policy, movedMap.KeyComparer);
    }
}
