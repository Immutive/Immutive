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
        var key = Regex.Match(path, @"(?<!\d)\d{5}(?!\d)");
        if (kind != "Modified" || !path.EndsWith(".Price", StringComparison.Ordinal) ||
            !key.Success || before is null || after is null)
            throw new InvalidOperationException("No keyed price");
        return new(int.Parse(key.Value), Convert.ToInt32(before), Convert.ToInt32(after));
    }

    private static Fact FromDelta(Aqua.GraphCompare.Delta delta)
    {
        if (delta.ChangeType == Aqua.GraphCompare.ChangeType.Update &&
            delta.PropertyFrom?.Name == nameof(Line.Price))
            for (var current = delta.Breadcrumb; current is not null; current = current.Parent)
                if (current.ItemFrom?.Instance is Line line)
                    return new(line.Id, Convert.ToInt32(delta.Old.Value), Convert.ToInt32(delta.New.Value));
        throw new InvalidOperationException("No keyed price");
    }
}
#endif
