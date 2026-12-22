using System.Globalization;
using System.Runtime.CompilerServices;
using Immutive.StructuralView;

namespace CombinationTests;

[GenerateStructureSchema("catalog")]
internal sealed record Catalog(Item[]? Items);
internal sealed record Item([property: StructureSchemaKey] int Id, int? Amount);

// 参照結果は入力の配列とキーだけで組み立てる。定義の作り方によらず同じ検査を行う。
// Derive expected results from arrays and keys alone for every way of building the schema.
internal static class CombinationCases
{
    private enum Choice { All, One, TwoThenOne, Numeric, Formatted }
    private static readonly StructureStyle Left = new()
    {
        DifferencesOnly = false, NumberFormat = "D2", Culture = CultureInfo.InvariantCulture
    };
    private static readonly StructureStyle Right = Left with { NumberFormat = "D3" };
    private static readonly StructurePath Items = StructurePath.Root.AppendMember("Items");

    internal static void Check(StructureSchema<Catalog>? reflection = null)
    {
        var item = StructureSchema.Define<Item>("item", b =>
        {
            b.Scalar("Id", x => x.Id);
            b.Scalar("Amount", x => x.Amount);
        });
        var manual = StructureSchema.Define<Catalog>("catalog", b =>
            b.Repeat("Items", x => x.Items, x => x.Id, item));
        var inputs = Inputs().ToArray();
        Require(inputs.Length == 26);
        Run("生成", Catalog.StructureSchema);
        Run("手書き", manual);
        if (reflection is not null) Run("Reflection", reflection);

        void Run(string name, StructureSchema<Catalog> schema)
        {
            int pairs = 0;
            foreach (var choice in Enum.GetValues<Choice>())
            {
                var (direct, reusedSelection) = Select(schema, choice);
                var trees = inputs.Select(reusedSelection.Read).ToArray();
                void CheckStandalone()
                {
                    foreach (var (input, tree) in inputs.Zip(trees))
                        CheckValues(Side.Select(input, input, choice), choice, tree);
                }
                CheckStandalone();
                for (int i = 0; i < inputs.Length; i++)
                for (int j = 0; j < inputs.Length; j++)
                {
                    try
                    {
                        var left = Side.Select(inputs[i], inputs[j], choice);
                        var right = Side.Select(inputs[j], inputs[i], choice);
                        var expected = Changes(left, right).ToArray();
                        var comparison = direct.Compare(inputs[i], inputs[j]);
                        CheckChanges(schema, comparison, expected, left, right);
                        CheckValues(left, choice, comparison.Before);
                        CheckValues(right, choice, comparison.After);
                        var reused = reusedSelection.CompareTrees(trees[i], trees[j]);
                        CheckChanges(schema, reused, expected, left, right);
                        var display = reused.ForDisplay(Left, Right);
                        Require(display.Changes.Select(c => c.Change).SequenceEqual(reused.Changes));
                        CheckSide(schema, left, right, choice, reused.Before, display.Before, display, Left);
                        CheckSide(schema, right, left, choice, reused.After, display.After, display, Right);
                        pairs++;
                    }
                    catch (Exception error)
                    {
                        throw new InvalidOperationException($"{name} {choice} 変更前 {i}、変更後 {j}", error);
                    }
                }
                CheckStandalone();
            }
            Require(pairs == 3380);
            CombinationLifetime.Check(schema);
            Console.WriteLine($"{name}　選択・比較・再比較・表示を {pairs} 組で確認しました。");
        }
    }

    private static IEnumerable<Catalog> Inputs()
    {
        yield return new(null);
        yield return new([]);
        int?[] amounts = [null, 0, 1];
        foreach (int first in new[] { 1, 2 })
        foreach (var amount in amounts)
        {
            yield return new([new(first, amount)]);
            foreach (var other in amounts)
                yield return new([new(first, amount), new(3 - first, other)]);
        }
    }

    private static (StructureSchema<Catalog> Direct, StructureSchema<Catalog> Reused)
        Select(StructureSchema<Catalog> schema, Choice choice)
    {
        var items = schema.GetFields().Single();
        var amount = schema.GetDescendants(items).Single(f => f.MemberId == "Amount");
        StructureSelection<Catalog> Use(StructureElementSelector condition) => schema.GetSelection(amount, condition);
        var dynamicSelection = choice switch
        {
            Choice.One => schema.Select(Use(StructureElementSelector.ByKey(items, 1))),
            Choice.TwoThenOne => schema.Select(Use(StructureElementSelector.ByKey(items, 2)),
                Use(StructureElementSelector.ByKey(items, 1))),
            Choice.Numeric => schema.Select(Use(StructureElementSelector.Where<int?>(items, amount, x => x == 1))),
            Choice.Formatted => schema.Select(Use(StructureElementSelector.WhereDisplayValue(items, amount, Left, s => s == "00"))),
            _ => schema.Select(Use(StructureElementSelector.All(items)))
        };
        var fields = Catalog.StructureFields.Items;
        if (choice is Choice.Numeric or Choice.Formatted)
        {
            if (!ReferenceEquals(schema, Catalog.StructureSchema)) return (dynamicSelection, dynamicSelection);
            var filter = choice == Choice.Numeric
                ? fields.Where(fields.Amount, x => x == 1)
                : fields.WhereDisplayValue(fields.Amount, Left, s => s == "00");
            return (schema.Select(filter.Amount), dynamicSelection);
        }

        var typedSelection = choice switch
        {
            Choice.One => Catalog.StructureSchema.Select(fields.ByKey(1).Amount),
            Choice.TwoThenOne => Catalog.StructureSchema.Select(fields.ByKey(2).Amount, fields.ByKey(1).Amount),
            _ => Catalog.StructureSchema.Select(fields.All().Amount)
        };
        var saved = typedSelection.SaveSelection();
        Require(dynamicSelection.SaveSelection() == saved);
        return (dynamicSelection, schema.RestoreSelection(saved));
    }

    private sealed record Side(Item[]? Source, Item[] Rows)
    {
        internal static Side Select(Catalog input, Catalog other, Choice choice)
        {
            bool Match(Item row) => choice switch
            {
                Choice.One => row.Id == 1,
                Choice.Numeric => Either(row, 1),
                Choice.Formatted => Either(row, 0),
                _ => true
            };
            bool Either(Item row, int value) => row.Amount == value ||
                other.Items?.Any(peer => peer.Id == row.Id && peer.Amount == value) == true;
            return new(input.Items, input.Items?.Where(Match).ToArray() ?? []);
        }

        internal Item? Find(int id) => Rows.SingleOrDefault(row => row.Id == id);
        internal int Position(Item row) => Array.IndexOf(Source!, row);
    }

    private sealed record Edit(StructureChangeKind Kind, StructurePath Path, int? Before = null, int? After = null);

    private static IEnumerable<Edit> Changes(Side left, Side right)
    {
        if (left.Source is null || right.Source is null)
        {
            if (left.Source != right.Source) yield return new(StructureChangeKind.Modified, Items);
            yield break;
        }

        // 削除は元の順、追加・値の変更は新しい順。共通の商品の相対順だけを最後に比較する。
        // Remove in original order, add and update in revised order, then compare the order of shared keys.
        foreach (var old in left.Rows)
            if (right.Find(old.Id) is null)
                yield return new(StructureChangeKind.Removed, Items.AppendKey(old.Id), Before: left.Position(old));
        foreach (var current in right.Rows)
        {
            if (left.Find(current.Id) is not { } old)
                yield return new(StructureChangeKind.Added, Items.AppendKey(current.Id), After: right.Position(current));
            else if (old.Amount != current.Amount)
                yield return new(StructureChangeKind.Modified, Amount(current.Id));
        }
        if (!Survivors(left, right).SequenceEqual(Survivors(right, left)))
            yield return new(StructureChangeKind.Reordered, Items);
    }

    private static IEnumerable<int> Survivors(Side side, Side peer) =>
        side.Rows.Select(row => row.Id).Where(id => peer.Find(id) is not null);

    private static void CheckChanges(StructureSchema<Catalog> schema, StructureComparison comparison,
        Edit[] expected, Side left, Side right)
    {
        Require(comparison.HasChanges == (expected.Length > 0));
        var actual = comparison.Changes.ToArray();
        Require(actual.Length == expected.Length);
        foreach (var (change, edit) in actual.Zip(expected))
        {
            Require(change.Kind == edit.Kind && change.Path.Equals(edit.Path));
            Require(change.BeforeIndex == edit.Before && change.AfterIndex == edit.After);
            Require(schema.TryGetField(change, out var field) && (edit.Path.Count switch
            {
                1 => field is { Kind: StructureFieldKind.Repeated, MemberId: "Items" },
                2 => field.Kind == StructureFieldKind.Group,
                _ => field is { Kind: StructureFieldKind.Scalar, MemberId: "Amount" }
            }));
            if (change.Kind == StructureChangeKind.Reordered)
            {
                Require(change.BeforeOrder.Cast<int>().SequenceEqual(Survivors(left, right)));
                Require(change.AfterOrder.Cast<int>().SequenceEqual(Survivors(right, left)));
            }
            if (edit.Path.Count == 3)
            {
                int id = (int)edit.Path[1].Key!;
                Require(Equals(change.Before!.Value, left.Find(id)!.Amount));
                Require(Equals(change.After!.Value, right.Find(id)!.Amount));
            }
        }
    }

    private static void CheckValues(Side side, Choice choice, StructureTree tree)
    {
        var values = tree.Values.ToArray();
        int[]? keys = choice switch { Choice.One => [1], Choice.TwoThenOne => [2, 1], _ => null };
        if (side.Source is null)
        {
            Require(values.Length == (keys?.Length ?? 1));
            foreach (var (index, value) in values.Index())
                Require(value.SelectionIndex == index && value.Status == StructureValueStatus.NullAncestor &&
                    value.Node is null && value.Path.Equals(Items));
            return;
        }

        // Values は要求順、ツリーと画面は元の入力順。欠けたキーは Values だけに残る。
        // Values follows request order and includes missing keys. The tree and display follow input order.
        Require(values.Length == (keys?.Length ?? side.Rows.Length));
        foreach (var (index, value) in values.Index())
        {
            Require(value.SelectionIndex == (keys is null ? 0 : index));
            var requested = keys is null ? side.Rows[index] : side.Find(keys[index]);
            if (requested is null)
                Require(value.Status == StructureValueStatus.Missing && value.Node is null && value.Path.Equals(Items));
            else
                Require(value.Status == StructureValueStatus.Present && value.ValueType == typeof(int?) &&
                    value.Path.Equals(Amount(requested.Id)) && Equals(value.Value, requested.Amount));
        }
    }

    private static void CheckSide(StructureSchema<Catalog> schema, Side side, Side peer, Choice choice, StructureTree tree,
        StructureDisplayTree screen, StructureDisplayComparison display, StructureStyle style)
    {
        CheckValues(side, choice, tree);
        if (side.Source is null)
        {
            Require(screen.Values.Single() is { IsNull: true });
            return;
        }
        var branches = tree.Root.Children.Single().Children;
        var rows = screen.Root!.Children.Single().Children;
        Require(branches.Count == side.Rows.Length && rows.Count == side.Rows.Length);
        foreach (var (index, item) in side.Rows.Index())
        {
            var path = Amount(item.Id);
            Require(branches[index].Path.Equals(path.Parent));
            Require(tree.TryGetNode(path, out var leaf) && Equals(leaf.Value, item.Amount));
            var row = rows[index];
            Require(row.SourceIndex == side.Position(item) && row.DisplayIndex == index);
            var cell = row.Children.Single();
            Require(schema.TryGetField(cell, out var field) && field.MemberId == "Amount");
            Require(cell.GetSourcePath().Equals(path) && Equals(cell.GetSourceNode().Value, item.Amount));
            Require(item.Amount is { } amount ? cell.Text == amount.ToString(style.NumberFormat, style.Culture) : cell.IsNull);
            var other = display.GetCounterpart(cell);
            Require(peer.Find(item.Id) is null ? other is null : other?.GetSourcePath().Equals(path) == true);
        }
    }

    private static StructurePath Amount(int id) => Items.AppendKey(id).AppendMember("Amount");

    private static void Require(bool condition, [CallerArgumentExpression(nameof(condition))] string? test = null)
    {
        if (!condition) throw new InvalidOperationException(test);
    }
}
