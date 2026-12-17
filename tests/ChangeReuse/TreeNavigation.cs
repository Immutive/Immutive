using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using Immutive.StructuralView;

internal static class TreeNavigation
{
    internal static void Check()
    {
        FindPriceByRelativePath();
        FindGeneratedAndReflectedMembers();
        WalkOnlyRequestedNodes();
        InspectEmptyGroupsAndNullValues();
        ReportOriginalPositions();
        DistinguishRulesFromValues();
        UseCase.Verified(9);
        UseCase.Verified(10);
    }

    private static void FindGeneratedAndReflectedMembers()
    {
        var line = StructurePath.Root.AppendMember("Lines").AppendKey(7);
        var code = line.AppendMember("Code");
        var amount = line.AppendMember("Detail").AppendMember("Amount");
        foreach (var schema in new[] { KeyedOrder.StructureSchema, StructureSchema.From<KeyedOrder>("order") })
        {
            var tree = schema.Read(new([new(7, new(120)), new(8, new(80))]));
            Assert(tree.TryGetNode(line, out var row));
            Assert(row!.TryGetNode(code.RelativeTo(line), out var id) && id.Value is 7);
            Assert(tree.TryGetNode(amount, out var price) && price.Value is 120);
            Assert(row.EnumerateScalars().Select(node => node.Path).ToHashSet().SetEquals([amount, code]));
            Assert(tree.Root.EnumerateNodes().Count() == 10);
        }
    }

    private static StructureSchema<Order> Orders(Func<Line, decimal> read)
    {
        var line = StructureSchema.Define<Line>("line", b => b.Scalar("UnitPrice", read));
        return StructureSchema.Define<Order>("order", b =>
            b.Repeat("Lines", x => x.Lines, x => x.Id, line, StringComparer.OrdinalIgnoreCase, "code"));
    }

    private static void FindPriceByRelativePath()
    {
        var tree = Orders(line => line.UnitPrice).Read(new("order", [new("a", 100), new("b", 200)]));
        var root = StructurePath.Root;
        var lines = root.AppendMember("Lines");
        var path = lines.AppendKey("B", StringComparer.OrdinalIgnoreCase, "code").AppendMember("UnitPrice");
        var relative = path.RelativeTo(lines);
        var group = tree.Root.Children.Single();
        Assert(group.GroupKind == StructureGroupKind.KeyedSequence && group.KeyType == typeof(string));
        Assert(group.TryGetNode(relative, out var found) && found.Value is 200m && found.Path[1].Key is "b");
        Assert(tree.TryGetNode(path, out var absolute) && ReferenceEquals(absolute, found));
        Assert(group.TryGetNode(root, out var self) && ReferenceEquals(self, group));
        Assert(!group.TryGetNode(path, out _));
        Assert(!group.TryGetNode(root.AppendKey("b"), out _));
        Assert(!group.TryGetNode(root.AppendIndex(1), out _));
        Assert(!found!.TryGetNode(relative, out _));

        // キーの表記が異なっても、同じ規則で作った位置を辞書キーとして使える。
        // Paths built with the same matching rule support dictionary lookup even if key spellings differ.
        var rebuilt = StructurePath.Create(found.Path.LeafFirst().Reverse());
        Assert(rebuilt.Equals(path) && rebuilt.GetHashCode() == path.GetHashCode());
        Assert(rebuilt[1].Key is "b" && rebuilt[1].KeyType == typeof(string));
        Assert(tree.TryGetNode(lines.Append(rebuilt[1]).Append(rebuilt.LastSegment!), out var again)
            && ReferenceEquals(again, found));
        Assert(lines.Concat(relative).Equals(path) && found.Path.RelativeTo(path).IsRoot);
        Assert(root.Concat(path).Equals(path) && path.Concat(root).Equals(path) && path.RelativeTo(root).Equals(path));
        Assert(root.LastSegment is null && !root.LeafFirst().Any() && StructurePath.Create([]).IsRoot);
        Throws<ArgumentException>(() => path.RelativeTo(lines.AppendKey("b")));
        Throws<ArgumentException>(() => root.AppendMember(" "));
        Throws<ArgumentOutOfRangeException>(() => root.AppendIndex(-1));
        Throws<ArgumentNullException>(() => StructurePath.Create([null!]));
        Throws<ArgumentNullException>(() => group.TryGetNode(null!, out _));
    }

    private static void WalkOnlyRequestedNodes()
    {
        int reads = 0;
        var tree = Orders(line => { reads++; return line.UnitPrice; }).Read(new("order", [new("a", 1), new("b", 2)]));
        var lines = tree.Root.Children.Single();
        var first = lines.EnumerateNodes().Take(2).ToArray();
        Assert(reads == 0 && ReferenceEquals(first[0], lines) && ReferenceEquals(first[1], lines.Children[0]));
        var price = lines.EnumerateScalars().First();
        Assert(reads == 1 && price.Value is 1m && price.GroupKind is null && price.KeyType is null);
        Assert(ReferenceEquals(price, price.EnumerateScalars().Single()));
        var firstLine = StructurePath.Root.AppendKey("a", StringComparer.OrdinalIgnoreCase, "code");
        var secondLine = StructurePath.Root.AppendKey("b", StringComparer.OrdinalIgnoreCase, "code");
        Assert(lines.EnumerateNodes().Select(n => n.Path.RelativeTo(lines.Path)).SequenceEqual([
            StructurePath.Root, firstLine, firstLine.AppendMember("UnitPrice"), secondLine, secondLine.AppendMember("UnitPrice")]));
        Assert(tree.Root.EnumerateScalars().Select(n => n.Value).SequenceEqual([1m, 2m]) && reads == 2);
    }

    private static void InspectEmptyGroupsAndNullValues()
    {
        var empty = KeyedOrder.StructureSchema.Read(new([]));
        Assert(empty.Root.GroupKind == StructureGroupKind.Object && empty.Root.KeyType is null);
        var lines = empty.Root.Children.Single();
        Assert(lines.GroupKind == StructureGroupKind.KeyedSequence && lines.KeyType == typeof(int));
        Assert(!lines.EnumerateScalars().Any() && ReferenceEquals(lines, lines.EnumerateNodes().Single()));
        var set = StructureSchema.From<HashSet<string?>>("codes").Read([null]);
        Assert(set.Root.GroupKind == StructureGroupKind.Set && set.Root.KeyType == typeof(string));
        var path = StructurePath.Root.AppendKey<string?>(null);
        Assert(set.TryGetNode(path, out var code) && code.Value is null && code.Path.LastSegment!.KeyType == typeof(string));
        Assert(StructurePath.Create(set.Values.Single().Path).Equals(path));
    }

    private static void ReportOriginalPositions()
    {
        var schema = Orders(line => line.UnitPrice);
        var lines = schema.GetRepeat<Line>("Lines");
        var price = lines.Element.GetField<decimal>("UnitPrice");
        var chosen = schema.Select(lines.Where(price, x => x >= 100).Get(price));
        var before = new Order("order", [new("x", 1), new("a", 100), new("b", 200)]);
        var after = new Order("order", [new("b", 200), new("x", 1), new("y", 2), new("c", 300)]);
        var changes = chosen.CompareTrees(chosen.Read(before), chosen.Read(after)).Changes.ToArray();
        Assert(changes.Length == 2 && changes.All(change => change.PolicyChanges == StructureCollectionPolicyChange.None));
        Assert(changes.Single(c => c.Kind == StructureChangeKind.Removed) is { BeforeIndex: 1, AfterIndex: null });
        Assert(changes.Single(c => c.Kind == StructureChangeKind.Added) is { BeforeIndex: null, AfterIndex: 3 });
        var reversed = before with { Lines = before.Lines.Reverse().ToArray() };
        Assert(chosen.Compare(before, reversed).Changes.Single() is
            { Kind: StructureChangeKind.Reordered, PolicyChanges: StructureCollectionPolicyChange.None,
              BeforeOrder: ["a", "b"], AfterOrder: ["b", "a"], BeforeIndex: null, AfterIndex: null });

        var positional = StructureSchema.From<Order>("order");
        var rows = positional.GetRepeat<Line>("Lines");
        var last = positional.Select(rows.ByIndex(3).Get(rows.Element.GetField<decimal>("UnitPrice")));
        var added = last.Compare(before, after).Changes.Single();
        Assert(added is { BeforeIndex: null, AfterIndex: 3 } && added.Path.LastSegment!.Index == 3);
        var list = last.Read(after).Root.Children.Single();
        Assert(list.GroupKind == StructureGroupKind.Sequence && list.KeyType is null && list.Children.Count == 1);
        Assert(list.TryGetNode(StructurePath.Root.AppendIndex(3), out var row) && row.Path.Equals(added.Path));
        Assert(!list.TryGetNode(StructurePath.Root.AppendIndex(0), out _));
    }

    private static void DistinguishRulesFromValues()
    {
        var map = StructureSchema.From<IReadOnlyDictionary<string, string>>("labels");
        var labels = new Dictionary<string, string>(StringComparer.Ordinal) { ["x"] = "red" };
        var ignoreCase = StringComparer.OrdinalIgnoreCase;
        var other = ImmutableDictionary.Create<string, string>(ignoreCase, ignoreCase).Add("x", "red");
        var policies = map.Compare(labels, other).Changes.Single();
        Assert(policies is { Kind: StructureChangeKind.Modified, Before.GroupKind: StructureGroupKind.Map,
            BeforeIndex: null, AfterIndex: null } && policies.Before.KeyType == typeof(string));
        Assert(policies.PolicyChanges == (StructureCollectionPolicyChange.KeyEquality | StructureCollectionPolicyChange.ValueEquality));

        var ordered = new OrderedDictionary<string, string>(StringComparer.Ordinal) { ["x"] = "red" };
        Assert(map.Compare(labels, ordered).Changes.Single().PolicyChanges == StructureCollectionPolicyChange.Domain);
        var updated = new Dictionary<string, string>(StringComparer.Ordinal) { ["x"] = "blue", ["y"] = "green" };
        var edits = map.Compare(labels, updated).Changes.ToArray();
        Assert(edits.Length == 2 && edits.All(c => c is
            { PolicyChanges: StructureCollectionPolicyChange.None, BeforeIndex: null, AfterIndex: null }));
    }

    private static void Assert(bool condition, [CallerArgumentExpression(nameof(condition))] string? expression = null)
    {
        if (!condition) throw new InvalidOperationException(expression);
    }

    private static void Throws<TException>(Action action) where TException : Exception
    {
        try { action(); }
        catch (TException) { return; }
        throw new InvalidOperationException(typeof(TException).Name);
    }
}
