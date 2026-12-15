using System.Collections.Immutable;
using Xunit;

namespace Immutive.ValueCollections.Tests;

public sealed class SetStandardInterfaceMutationTests
{
    [Theory]
    [InlineData(ValueSetStorage.PersistentHash)]
    [InlineData(ValueSetStorage.Hash)]
    [InlineData(ValueSetStorage.Sorted)]
    [InlineData(ValueSetStorage.Frozen)]
    public void Standard_set_algebra_distinguishes_union_intersection_and_differences(ValueSetStorage storage)
    {
        var policy = StringComparer.OrdinalIgnoreCase;
        IImmutableSet<string> source = new ValueSetBuilder<string>(["A", "b"], storage,
            policy, storage == ValueSetStorage.Sorted ? policy : null).Build();
        var retained = source.ToArray();
        int hash = source.GetHashCode();
        string[] other = ["B", "c", "C"];

        (IImmutableSet<string> Result, string[] Expected)[] cases =
        [
            (source.Union(other), ["a", "b", "c"]),
            (source.Intersect(other), ["b"]),
            (source.Except(other), ["a"]),
            (source.SymmetricExcept(other), ["a", "c"]),
            (source.Union([]), ["a", "b"]),
            (source.Intersect([]), []),
        ];

        foreach (var (result, expected) in cases)
        {
            Assert.Equal(expected.Length, result.Count);
            Assert.True(new HashSet<string>(expected, policy).SetEquals(result));
            Assert.Same(policy, Assert.IsAssignableFrom<IValueSet<string>>(result).ElementComparer);
        }
        Assert.Equal(retained, source.ToArray());
        Assert.Equal(hash, source.GetHashCode());
    }

    [Fact]
    public void Persistent_set_operators_agree_with_value_equality_and_null_semantics()
    {
        var first = new ValueSet<int>([1, 2]);
        var equal = new ValueSet<int>([2, 1]);
        var different = new ValueSet<int>([1, 3]);
        (ValueSet<int>? Left, ValueSet<int>? Right, bool Equal)[] cases =
        [
            (first, equal, true), (first, different, false),
            (first, null, false), (null, first, false), (null, null, true),
        ];
        foreach (var (left, right, expected) in cases)
        {
            Assert.Equal(expected, object.Equals(left, right));
            Assert.Equal(expected, left == right);
            Assert.Equal(!expected, left != right);
        }
    }
}
