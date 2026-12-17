using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using Immutive.StructuralView;
using Policy = Immutive.StructuralView.StructureCollectionPolicyChange;

namespace StockChanges;

[GenerateStructureSchema("stock")]
internal sealed record Stock(IReadOnlyDictionary<string, string> Labels, IReadOnlySet<string> Codes);

internal static class CollectionSemantics
{
    internal static void Check()
    {
        var manual = StructureSchema.Define<Stock>("stock", b =>
        {
            b.DictionaryValues<IReadOnlyDictionary<string, string>, string, string>("Labels", x => x.Labels);
            b.SetValues<IReadOnlySet<string>, string>("Codes", x => x.Codes);
        });
        foreach (var full in new[] { Stock.StructureSchema, manual, StructureSchema.From<Stock>("stock") })
        {
            var labels = full.GetRepeat<string>("Labels");
            var label = labels.Element.GetField<string>();
            var keys = full.Select(labels.AllKeys());
            var values = full.Select(labels.All().Get(label));
            var both = full.Select(labels.AllKeys(), labels.All().Get(label));
            foreach (var definition in new[] { full, keys, values, both })
            {
                CheckOrder(definition);
                CheckPolicies(definition, keysOnly: definition == keys);
            }

            // 対象が一つなら、その前後の要素が動いても並べ替えは生じない。
            // Only one item survives selection, so its relative order cannot change.
            foreach (var single in new[] { full.Select(labels.Key("a")), full.Select(labels.ByKey("a").Get(label)) })
            foreach (var result in Compare(single, Ordered("ab"), Ordered("ba")))
                Assert(!result.HasChanges);
            CheckImplementations(full);
            RejectUnknownEquality(full);
        }
    }

    private static IEnumerable<StructureComparison> Compare(StructureSchema<Stock> schema, Stock before, Stock after)
    {
        yield return schema.Compare(before, after);
        yield return schema.CompareTrees(schema.Read(before), schema.Read(after));
    }

    private static Stock Ordered(string codes)
    {
        var items = new OrderedDictionary<string, string>();
        foreach (var code in codes) items.Add(code.ToString(), code.ToString());
        return new(items, ImmutableHashSet<string>.Empty);
    }

    private static void CheckOrder(StructureSchema<Stock> schema)
    {
        var before = Ordered("ab");
        var after = Ordered("ba");
        var first = before with { Labels = new Dictionary<string, string>(before.Labels) };
        var second = after with { Labels = new Dictionary<string, string>(after.Labels) };
        foreach (var result in Compare(schema, first, second))
            Assert(!result.HasChanges && !result.Changes.Any());
        foreach (var result in Compare(schema, before, after))
            Assert(result.Changes.Single() is { Kind: StructureChangeKind.Reordered,
                BeforeOrder: ["a", "b"], AfterOrder: ["b", "a"] });

        // x の削除と y の追加は、残った a と b の相対順とは独立。
        // Removing x and adding y are independent of the relative order of a and b.
        foreach (bool reverse in new[] { false, true })
        foreach (var result in Compare(schema, Ordered("xab"), Ordered(reverse ? "bya" : "ayb")))
        {
            var changes = result.Changes.ToArray();
            Assert(changes.Length == (reverse ? 3 : 2));
            Assert(changes.Single(c => c.Kind == StructureChangeKind.Removed).Before!.Path[^1].Key is "x");
            Assert(changes.Single(c => c.Kind == StructureChangeKind.Added).After!.Path[^1].Key is "y");
            if (reverse)
                Assert(changes.Single(c => c.Kind == StructureChangeKind.Reordered) is
                    { BeforeOrder: ["a", "b"], AfterOrder: ["b", "a"] });
        }
    }

    private static void CheckPolicies(StructureSchema<Stock> schema, bool keysOnly)
    {
        static Stock Build(Policy policy, string label)
        {
            var keys = policy.HasFlag(Policy.KeyEquality) ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
            var values = policy.HasFlag(Policy.ValueEquality) ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
            return new(ImmutableDictionary.Create<string, string>(keys, values).Add("A", label),
                ImmutableHashSet<string>.Empty);
        }

        var first = Build(Policy.None, "Alpha");
        // キーだけを選んだときは、値の比較規則の違いも値そのものの違いも対象外。
        // A key-only selection ignores both value changes and differences in value comparers.
        foreach (var policy in new[] { Policy.KeyEquality, Policy.ValueEquality, Policy.KeyEquality | Policy.ValueEquality })
        foreach (var result in Compare(schema, first, Build(policy, "Alpha")))
        {
            var expected = keysOnly ? policy & Policy.KeyEquality : policy;
            if (expected == Policy.None) Assert(!result.HasChanges);
            else
            {
                var change = result.Changes.Single();
                Assert(change is { Kind: StructureChangeKind.Modified, Path: [{ MemberId: "Labels" }] } &&
                    change.PolicyChanges == expected);
            }
        }
        foreach (var result in Compare(schema, first, Build(Policy.None, "Beta")))
        {
            if (keysOnly) Assert(!result.HasChanges);
            else Assert(result.Changes.Single() is { Kind: StructureChangeKind.Modified,
                Before.Value: "Alpha", After.Value: "Beta", PolicyChanges: Policy.None });
        }
    }

    private static void CheckImplementations(StructureSchema<Stock> schema)
    {
        var comparer = StringComparer.OrdinalIgnoreCase;
        IReadOnlyDictionary<string, string>[] Labels(string key, string value) =>
        [
            new Dictionary<string, string>(comparer) { [key] = value },
            ImmutableDictionary.Create<string, string>(comparer).Add(key, value),
            new Dictionary<string, string>(comparer) { [key] = value }.ToFrozenDictionary(comparer),
            new SortedDictionary<string, string>(comparer) { [key] = value },
            new SortedList<string, string>(comparer) { [key] = value },
            ImmutableSortedDictionary.Create<string, string>(comparer).Add(key, value)
        ];
        IReadOnlySet<string>[] Codes(string key) =>
        [
            new HashSet<string>(comparer) { key }, ImmutableHashSet.Create(comparer, key),
            new[] { key }.ToFrozenSet(comparer), new SortedSet<string>(comparer) { key },
            ImmutableSortedSet.Create(comparer, key)
        ];

        var baseline = new Stock(Labels("a", "Alpha")[0], Codes("a")[0]);
        foreach (var (leftMap, rightMap) in Labels("a", "Alpha").Zip(Labels("A", "Beta")))
        foreach (var (leftSet, rightSet) in Codes("a").Zip(Codes("A")))
        {
            var left = new Stock(leftMap, leftSet);
            var right = new Stock(rightMap, rightSet);
            Assert(!schema.Compare(left, baseline).HasChanges);
            foreach (var comparison in Compare(schema, left, right))
            {
                var changes = comparison.Changes.ToArray();
                Assert(changes.Length == 2);
                Assert(changes.All(change => change.Kind == StructureChangeKind.Modified &&
                    change.Before!.Path[^1].Key is "a" && change.After!.Path[^1].Key is "A"));
                Assert(changes.Single(c => c.Path[0].MemberId == "Labels") is { Before.Value: "Alpha", After.Value: "Beta" });
                Assert(changes.Single(c => c.Path[0].MemberId == "Codes") is { Before.Value: "a", After.Value: "A" });
            }
        }
    }

    private static void RejectUnknownEquality(StructureSchema<Stock> schema)
    {
        var valid = new Stock(new Dictionary<string, string> { ["a"] = "A" }, new HashSet<string> { "a" });
        // 文字列を文化圏の規則で並べる場合、キー照合に必要なハッシュ規則を決められない。
        // The library cannot infer a compatible hash rule from a culture-specific sort order.
        var byName = StringComparer.InvariantCulture;
        var map = valid with { Labels = new SortedDictionary<string, string>(byName) { ["a"] = "A" } };
        var set = valid with { Codes = new SortedSet<string>(byName) { "a" } };
        foreach (var input in new[] { map, set })
        {
            Reject(() => schema.Read(input).Root.EnumerateNodes().ToArray());
            Reject(() => schema.Compare(valid, input).Changes.ToArray());
            Reject(() => schema.CompareTrees(schema.Read(input), schema.Read(valid)).Changes.ToArray());
        }

        static void Reject(Action evaluate)
        {
            try { evaluate(); }
            catch (NotSupportedException) { return; }
            throw new InvalidOperationException("照合規則が分からないまま評価しました。");
        }
    }

    private static void Assert(bool condition, [CallerArgumentExpression(nameof(condition))] string? expression = null)
    {
        if (!condition) throw new InvalidOperationException(expression);
    }
}
