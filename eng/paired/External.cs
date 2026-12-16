#if EXTERNAL
using KellermanSoftware.CompareNetObjects;
using System.Text.RegularExpressions;
using Differ = ObjectDiff.ObjectDiffer;

internal static class External
{
    internal static IEnumerable<Probe> Create()
    {
        var full = Comparer(int.MaxValue);
        var first = Comparer(1);
        var smart = SmartObjectDiffKit.ObjectDiffer.Create().Build();
        var aqua = new Aqua.GraphCompare.GraphComparer();
        var options = new ObjectDiff.DiffOptions().MatchCollectionElementsByKey<Line>(line => line.Id);

        yield return new("CompareNETObjects", (l, r) => full.Compare(l, r).Differences.Count(),
            (l, r) => !first.Compare(l, r).AreEqual, (l, r) => full.Compare(l, r).Differences.Select(d =>
                Read("Modified", d.GetShortItem(), d.Object1Value, d.Object2Value)), true);
        yield return new("SmartObjectDiffKit", (l, r) => smart.Compare(l, r).Differences.Count(),
            (l, r) => !smart.Compare(l, r).IsEqual, (l, r) => smart.Compare(l, r).Differences.Select(d =>
                Read(d.DifferenceType.ToString(), d.PropertyPath, d.OldValue, d.NewValue)), true);
        yield return new("ObjectDiff.Net", (l, r) => Differ.Compare(l, r, options).Changes.Count(),
            (l, r) => !Differ.Compare(l, r, options).AreEqual, (l, r) => Differ.Compare(l, r, options).Changes.Select(d =>
                Read(d.Kind.ToString(), d.Path.ToString()!, d.OldValue, d.NewValue)), true);
        yield return new("aqua-graphcompare", (l, r) => aqua.Compare(l, r).Deltas.Count(),
            (l, r) => !aqua.Compare(l, r).IsMatch, (l, r) => aqua.Compare(l, r).Deltas.Select(FromDelta), true, 128);
    }

    private static CompareLogic Comparer(int limit)
    {
        var logic = new CompareLogic();
        logic.Config.MaxDifferences = limit;
        logic.Config.IgnoreCollectionOrder = true;
        logic.Config.CollectionMatchingSpec.Add(typeof(Line), new[] { nameof(Line.Id) });
        return logic;
    }

    private static Fact Read(string kind, string path, object? before, object? after)
    {
        var key = Regex.Match(path, @"^Lines\[(?:Id:)?([0-9]+)\]\.Price$");
        if (kind != "Modified" || !key.Success || before is null || after is null)
            throw new InvalidOperationException("No keyed price");
        return new(int.Parse(key.Groups[1].Value), Convert.ToInt32(before), Convert.ToInt32(after));
    }

    private static Fact FromDelta(Aqua.GraphCompare.Delta delta)
    {
        if (delta.ChangeType == Aqua.GraphCompare.ChangeType.Update &&
            delta.PropertyFrom?.Name == nameof(Line.Price) && delta.PropertyTo?.Name == nameof(Line.Price) &&
            delta.Breadcrumb.ItemFrom?.Instance is Line left && delta.Breadcrumb.ItemTo?.Instance is Line right &&
            left.Id == right.Id && delta.Old.Value is int before && delta.New.Value is int after)
            return new(left.Id, before, after);
        throw new InvalidOperationException("No keyed price");
    }
}
#endif
