using System.Globalization;
using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;
using Xunit;

namespace Immutive.StructuralView.Checks;

[GenerateStructureSchema("inventory")]
public sealed record Inventory(Product[] Products, int?[] Counts, IReadOnlyDictionary<int, int?> Prices);
public sealed record Product([property: StructureSchemaKey] int Id, string Code, Package? Package);
public sealed record Package(int Units, double Weight);

public sealed class QualityProperties
{
    // Each slot shrinks independently. A shorter counterexample keeps the same
    // interpretation of all remaining slots, and uses zero for missing ones.
    private const int Width = 52;
    public static class Samples
    {
        public static Arbitrary<int[]> Inputs() =>
            Arb.From(Gen.ArrayOf(Gen.Choose(0, 240000), Width * 2 + 1), ArbMap.Default.ArbFor<int[]>().Shrinker);
    }

    private static Inventory Sample(int[] input, int start)
    {
        int Read(int n, int range) => start + n < input.Length ? input[start + n] % range : 0;
        int? Number(int n) => Read(n, 4) == 0 ? null : Read(n + 1, 9) - 4;
        double[] weights = [double.NaN, double.NegativeInfinity, double.PositiveInfinity, -0d, 0d,
            double.MaxValue, double.Epsilon, 1.25];
        var products = Enumerable.Range(0, 6).Where(k => Read(k * 6, 2) == 1)
            .OrderBy(k => Read(k * 6 + 1, 240000))
            .Select(k => new Product(k, Read(k * 6 + 2, 2) == 0 ? "a" : "A",
                Read(k * 6 + 3, 3) == 0 ? null : new Package(Read(k * 6 + 4, 5), weights[Read(k * 6 + 5, 8)])))
            .ToArray();
        var counts = Enumerable.Range(0, Read(36, 4)).Select(k => Number(37 + k * 2)).ToArray();
        var prices = Enumerable.Range(0, 3).Where(k => Read(43 + k * 3, 2) == 1)
            .ToDictionary(k => k, k => Number(44 + k * 3));
        return new(products, counts, prices);
    }

    private static readonly StructureSchema<Inventory> Reflected = StructureSchema.From<Inventory>("inventory");
    private static readonly StructureSchema<Inventory> Composite = StructureSchema.From<Inventory>("inventory", r =>
    {
        var comparer = EqualityComparer<(int Id, string Code)>.Create(
            (a, b) => a.Id == b.Id && StringComparer.OrdinalIgnoreCase.Equals(a.Code, b.Code),
            a => HashCode.Combine(a.Id, StringComparer.OrdinalIgnoreCase.GetHashCode(a.Code)));
        var item = r.For<Product>();
        item.KeyBy(x => (x.Id, x.Code), comparer, "id-code/v1");
        item.Member(x => x.Code).Ignore();
    });
    private static readonly StructureSchema<Inventory> Positional = StructureSchema.From<Inventory>("inventory", r =>
    {
        r.For<Product>().Positional();
        r.For<Package>().Member(x => x.Weight).Ignore();
    });
    private static readonly StructureSchema<Inventory> Atomic = StructureSchema.From<Inventory>("inventory", r =>
        r.For<Package>().AsScalar());

    [Property(MaxTest = 144, Replay = "123,457", Arbitrary = new[] { typeof(Samples) })]
    public void MixedModelsRespectPathsInversesAndRendering(int[] input)
    {
        var before = Sample(input, 0);
        var copy = new Inventory(before.Products.Select(p => p with { }).ToArray(), [.. before.Counts],
            before.Prices.Reverse().ToDictionary());
        var after = input.LastOrDefault() % 3 == 0 ? copy : Sample(input, Width);
        var recased = copy with { Products = copy.Products.Select(p => p with { Code = "A" }).ToArray() };
        Assert.Empty(Composite.Compare(before, recased).Changes);
        var generated = Inventory.StructureSchema.Compare(before, after);
        var reflected = Reflected.Compare(before, after);
        Assert.Equal(generated.Before.Values.Select(v => (v.Path, v.Value)),
            reflected.Before.Values.Select(v => (v.Path, v.Value)));
        CheckChanges(generated.Changes.ToArray(), reflected.Changes.ToArray(), inverse: false);
        foreach (var schema in new[] { Inventory.StructureSchema, Reflected, Composite, Positional, Atomic })
        {
            Assert.False(schema.Compare(before, copy).HasChanges);
            var direct = schema.Compare(before, after);
            var changes = direct.Changes.ToArray();
            Assert.Equal(changes.Length != 0, direct.HasChanges);
            var reuse = schema.CompareTrees(schema.Read(before), schema.Read(after));
            CheckChanges(changes, reuse.Changes.ToArray(), inverse: false);
            CheckChanges(changes, schema.Compare(after, before).Changes.ToArray(), inverse: true);
            CheckDisplay(direct, changes, input.Length);
        }
    }

    private static void CheckChanges(StructureChange[] expected, StructureChange[] actual, bool inverse)
    {
        Assert.Equal(expected.Length, actual.Length);
        var byPath = actual.ToDictionary(c => c.Path);
        if (!inverse)
            foreach (var (x, y) in expected.Zip(actual)) CheckPath(x.Path, y.Path);
        foreach (var x in expected)
        {
            var y = byPath[x.Path];
            var kind = x.Kind switch
            {
                StructureChangeKind.Added when inverse => StructureChangeKind.Removed,
                StructureChangeKind.Removed when inverse => StructureChangeKind.Added,
                _ => x.Kind
            };
            Assert.Equal(kind, y.Kind);
            Assert.Equal(x.BeforeIndex, inverse ? y.AfterIndex : y.BeforeIndex);
            Assert.Equal(x.AfterIndex, inverse ? y.BeforeIndex : y.AfterIndex);
            CheckNode(x.Before, inverse ? y.After : y.Before);
            CheckNode(x.After, inverse ? y.Before : y.After);
            Assert.Equal(x.BeforeOrder, inverse ? y.AfterOrder : y.BeforeOrder);
            Assert.Equal(x.AfterOrder, inverse ? y.BeforeOrder : y.AfterOrder);
        }

        static void CheckNode(StructureNode? x, StructureNode? y)
        {
            Assert.Equal(x?.Kind, y?.Kind);
            CheckPath(x?.Path, y?.Path);
            if (x?.Kind == StructureNodeKind.Scalar) Assert.Equal(x.Value, y!.Value);
        }
    }

    // xUnit enumerates paths as collections of segment wrappers. Use the
    // logical path equality, which preserves the original key comparer.
    private static void CheckPath(StructurePath? x, StructurePath? y)
    {
        if (!Equals(x, y)) Assert.Fail($"Logical paths differ ({x}, {y})");
    }

    private static void CheckDisplay(StructureComparison result, StructureChange[] changes, int seed)
    {
        var full = new StructureStyle { DifferencesOnly = false, Culture = CultureInfo.InvariantCulture };
        var hidden = full with { HiddenPaths = [StructurePath.Root] };
        foreach (var view in new[] { result.ForDisplay(full), result.ForDisplay(hidden, full),
            result.ForDisplay(full with { DifferencesOnly = true, Culture = CultureInfo.GetCultureInfo("fr-FR") }) })
        {
            Assert.Equal(changes, view.Changes.Select(c => c.Change));
            CheckSide(view.Before, result.Before);
            CheckSide(view.After, result.After);
        }
        Assert.All(result.ForDisplay(hidden).Changes, c => Assert.Equal(StructureChangeVisibility.Hidden, c.Visibility));
        Assert.Equal(changes, result.Changes);

        void CheckSide(StructureDisplayTree display, StructureTree tree)
        {
            foreach (var node in display.EnumerateNodes())
            {
                var path = node.GetSourcePath();
                Assert.True(tree.TryGetNode(path, out var found));
                CheckPath(path, found.Path);
                CheckPath(path, node.GetSourceNode().Path);
                int split = seed % (path.Count + 1);
                var prefix = StructurePath.Create(path.Take(split));
                var suffix = StructurePath.Create(path.Skip(split));
                Assert.True(path.StartsWith(prefix));
                CheckPath(suffix, path.RelativeTo(prefix));
                var rebuilt = prefix.Concat(suffix);
                CheckPath(path, rebuilt);
                Assert.Equal(path.GetHashCode(), rebuilt.GetHashCode());
                Assert.Equal(path.Reverse(), path.LeafFirst());
            }
        }
    }
}
