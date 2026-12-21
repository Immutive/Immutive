using Xunit;

namespace Immutive.StructuralView.Checks;

// Stryker runs this small deterministic set on every mutant, without inferring
// which tests to skip from code coverage. The bigger search runs separately.
public sealed class MutationChecks
{
    [Fact]
    public void BothTreeArgumentsAreRequired()
    {
        var schema = Order.StructureSchema;
        var tree = schema.Read(Order.Create([7]));
        Assert.Throws<ArgumentNullException>("before", () => schema.CompareTrees(null!, tree));
        Assert.Throws<ArgumentNullException>("after", () => schema.CompareTrees(tree, null!));
    }

    [Fact]
    public void OnlyTheOrderOfSurvivorsMatters()
    {
        var schema = Order.StructureSchema;
        var before = Order.Create([5, 2, 8, 3]);
        var after = Order.Create([7, 2, 3, 8], 10);
        var result = schema.Compare(before, after);
        var changes = result.Changes.ToArray();
        Assert.Equal([StructureChangeKind.Removed, StructureChangeKind.Added, StructureChangeKind.Modified,
            StructureChangeKind.Modified, StructureChangeKind.Modified, StructureChangeKind.Reordered],
            changes.Select(c => c.Kind));
        Assert.Equal([5, 7, 2, 3, 8], changes.Take(5).Select(c => c.Path[1].Key));
        Assert.Equal([2, 8, 3], changes[^1].BeforeOrder);
        Assert.Equal([2, 3, 8], changes[^1].AfterOrder);

        // An unpaired element is distinct from a matched group changing to null.
        var view = result.ForDisplay(new());
        Assert.False(view.Changes[0].Before!.IsBoundary);
        Assert.False(view.Changes[1].After!.IsBoundary);
        Assert.Equal([StructureChangeKind.Removed, StructureChangeKind.Added],
            schema.Compare(before, Order.Create([2, 7, 8, 3])).Changes.Select(c => c.Kind));
        Assert.Empty(schema.Compare(before, Order.Create([5, 2, 8, 3])).Changes);
        Assert.Empty(schema.Compare(before, before).Changes);
        Assert.Equal(4, schema.Compare(before, Order.Create([], 100)).Changes.Count());
    }

    [Fact]
    public void ASecondInversionCannotCancelTheFirst()
    {
        var result = Order.StructureSchema.Compare(Order.Create([0, 1, 2]), Order.Create([2, 1, 0]));
        var change = Assert.Single(result.ForDisplay(new()).Changes);
        Assert.Equal(StructureChangeVisibility.Visible, change.Visibility);
    }

    [Theory]
    [InlineData(7, 7, StructureChangeVisibility.Visible)]
    [InlineData(6, 7, StructureChangeVisibility.PartiallyVisible)]
    [InlineData(7, 6, StructureChangeVisibility.PartiallyVisible)]
    [InlineData(6, 6, StructureChangeVisibility.PartiallyVisible)]
    [InlineData(5, 7, StructureChangeVisibility.Hidden)]
    [InlineData(0, 0, StructureChangeVisibility.Hidden)]
    public void ReorderRequiresTwoInvertedKeysVisibleOnBothSides(int left, int right, StructureChangeVisibility expected)
    {
        var result = Order.StructureSchema.Compare(Order.Create([0, 1, 2]), Order.Create([0, 2, 1]));
        var change = Assert.Single(result.Changes);
        var view = result.ForDisplay(Order.Visible(3, left), Order.Visible(3, right));
        var visible = Assert.Single(view.Changes);
        Assert.Same(change, visible.Change);
        Assert.Equal(expected, visible.Visibility);
    }
}
