using System.Runtime.CompilerServices;
using Immutive.StructuralView;

namespace OrderFlow;

[GenerateStructureSchema("warehouses")]
internal sealed record Warehouses(Warehouse[] Sites);
internal sealed record Warehouse(Dictionary<string, Package> Packages);
internal sealed record Package(int Key, int AllKeys);

[GenerateStructureSchema("inventory-grid")]
internal sealed record InventoryGrid(int[,] Units);

internal static class MapAndCoordinate
{
    internal static void Run()
    {
        var items = Products.StructureFields.Items;
        var products = Products.StructureSchema;
        var saved = products.Select(items.AllKeys()).SaveSelection();
        var one = products.Select(items.Key("a")).SaveSelection();
        var product = StructureSchema.Define<Product>("product", b => b.Scalar("Price", p => p.Price));
        var manual = StructureSchema.Define<Products>("products", b =>
            b.Dictionary<Dictionary<string, Product>, string, Product>("Items", p => p.Items, product));

        foreach (var schema in new[] { products, manual, StructureSchema.From<Products>("products") })
        {
            var map = schema.GetRepeat<Product>("Items");
            Check(schema.Select(map.AllKeys()).SaveSelection() == saved);
            Check(schema.Select(map.Key("a")).SaveSelection() == one);
            var repeat = schema.GetFields().Single(f => f.MemberId == "Items");
            var key = schema.GetFields(repeat).Single(f => f.IsMapKey);
            var dynamicKey = schema.GetSelection(key, StructureElementSelector.ByKey(repeat, "a"));
            Check(schema.Select(dynamicKey).SaveSelection() == one);
            Reject(() => map.Key(1));
            Reject(() => map.ByCoordinate(1, 2));

            // 比較器が同一と判定するキーは対応付ける。表記は左右で保持する。
            // Match equivalent keys, preserving the spelling on each side.
            var before = new Products(new(StringComparer.OrdinalIgnoreCase)
                { ["A"] = new(1, 10m), ["B"] = new(2, 20m) }, []);
            var after = new Products(new(StringComparer.OrdinalIgnoreCase)
                { ["a"] = new(1, 15m), ["C"] = new(3, 30m) }, []);
            var selected = schema.RestoreSelection(saved);
            var comparison = selected.Compare(before, after);
            var changes = comparison.Changes.ToArray();
            Check(changes.Length == 2);
            Check(changes.Single(c => c.Kind == StructureChangeKind.Removed).Before!.Value is "B");
            Check(changes.Single(c => c.Kind == StructureChangeKind.Added).After!.Value is "C");
            var single = schema.RestoreSelection(one);
            Check(!single.Compare(before, after).HasChanges);
            Check(single.Read(before).Values.Single() is { IsMapKey: true, Value: "A" });
            Check(single.Read(after).Values.Single() is { IsMapKey: true, Value: "a" });
            Check(single.Read(new(new(), [])).Values.Single().Status == StructureValueStatus.Missing);
            _ = comparison.RenderMarkdown();
            _ = comparison.RenderHtml();
            Check(before.Items.Values.Concat(after.Items.Values).All(p => p.Reads == 0));
        }

        var prices = Stock.StructureFields.Prices;
        var stock = Stock.StructureSchema;
        var stockKeys = stock.Select(prices.AllKeys());
        var input = new Stock(new() { ["A"] = 15m }, ["A"]);
        Check(stockKeys.Read(input).Values.Single() is { IsMapKey: true, Value: "A" });
        // キーと値を同時に選んでもツリー上の位置は一つ。Values では両方を選択順に区別する。
        // The key and value share one tree location. Values distinguishes them in selection order.
        var both = stock.Select(prices.Key("A"), prices.ByKey("A"));
        var tree = stock.RestoreSelection(both.SaveSelection()).Read(input);
        var values = tree.Values.ToArray();
        Check(values is [{ IsMapKey: true, SelectionIndex: 0, Value: "A" },
            { IsMapKey: false, SelectionIndex: 1, Value: 15m }]);
        Check(values[0].Path.Equals(values[1].Path));
        Check(tree.TryGetNode(values[0].Path, out var node) && node.Value is 15m);

        // When the entry is missing, match both results to the original requests by index.
        // 項目が見つからないときは、選択番号でキーと値の指定を区別する。
        var missing = stock.RestoreSelectionParts(both.ExportSelection()).Read(new(new(), [])).Values.ToArray();
        Check(missing is [{ Status: StructureValueStatus.Missing, SelectionIndex: 0 },
            { Status: StructureValueStatus.Missing, SelectionIndex: 1 }]);
        Check(missing[0].Path.Equals(missing[1].Path) && missing[0].Path.Equals(values[0].Path.Parent));
        Check(stock.Select(Stock.StructureFields.Codes.AllKeys()).Read(input).Values.Single()
            is { IsMapKey: false, Value: "A" });

        // 入れ子と同名のメンバーがあっても、辞書のキーと値側の項目を選び分ける。
        // Select the dictionary key separately from members named Key and AllKeys on the nested value.
        var warehouses = Warehouses.StructureSchema;
        var packages = Warehouses.StructureFields.Sites.ByIndex(1).Packages;
        var selection = warehouses.Select(packages.Key("B"), packages.ByKey("B").Key, packages.ByKey("B").AllKeys);
        var nested = new Warehouses([new(new()), new(new() { ["B"] = new(4, 5) })]);
        Check(warehouses.RestoreSelection(selection.SaveSelection()).Read(nested).Values.ToArray()
            is [{ IsMapKey: true, Value: "B" }, { Value: 4 }, { Value: 5 }]);
        Check(warehouses.Select(packages.AllKeys()).Read(nested).Values.Single().Value is "B");
        Reject(() => StructureSchema.From<Stock>("stock").Select(prices.AllKeys()));
        CheckCoordinates();
        GridPlacement.Run();
        CheckGridTypeIds();
        UseCase.Verified(19);
    }

    private static void CheckCoordinates()
    {
        var schema = StructureSchema.From<int[,]>("locations");
        var cells = schema.GetRepeat<int>("Cells");
        var item = cells.Element.GetField<int>();
        int[] indices = [-2, 5];
        var target = cells.ByCoordinate(indices).Get(item);
        indices[0] = 0;
        var saved = schema.Select(target).SaveSelection();
        var repeat = schema.GetFields().Single(f => f.MemberId == "Cells");
        var element = schema.GetFields(repeat).Single(f => !f.IsMapKey);
        var dynamicCell = schema.GetSelection(element, StructureElementSelector.ByCoordinate(repeat, -2, 5));
        Check(schema.Select(dynamicCell).SaveSelection() == saved);
        var chosen = schema.RestoreSelection(saved);
        var input = (int[,])Array.CreateInstance(typeof(int), [2, 3], [-2, 4]);
        input[-2, 5] = 17;
        var value = chosen.Read(input).Values.Single();
        Check(value.Value is 17 && value.Path[^1].Key is IReadOnlyList<int> and [-2, 5]);
        Check(value.Path.ToString().EndsWith("[-2,5]", StringComparison.Ordinal));
        var after = (int[,])input.Clone();
        after[-2, 5] = 18;
        after[-1, 4] = 1;
        Check(chosen.Compare(input, after).Changes.Single().After!.Value is 18);
        Check(chosen.Read(new int[1, 1]).Values.Single().Status == StructureValueStatus.Missing);
        Reject(() => cells.ByCoordinate(0));
        Reject(() => schema.Select(cells.ByCoordinate(0, 1, 2).Get(item)));
        Reject(() => StructureSchema.From<int[,,]>("locations").RestoreSelection(saved));
    }

    private static void CheckGridTypeIds()
    {
        // This model has just three types to identify. Keep their IDs stable across upgrades.
        // このモデルで識別する型は三つだけ。更新後もそれぞれ同じ ID を使う。
        static string TypeId(Type type) =>
            type == typeof(int) ? "quantity" :
            typeof(IReadOnlyList<int>).IsAssignableFrom(type) ? "coordinate" :
            typeof(IReadOnlyList<(int LowerBound, int Length)>).IsAssignableFrom(type) ? "shape" :
            throw new NotSupportedException($"Unknown inventory type {type}.");

        var generated = InventoryGrid.StructureSchema;
        var grid = InventoryGrid.StructureFields.Units;
        var saved = generated.Select(grid.Shape, grid.Cells.ByCoordinate(0, 1)).SaveSelection();
        var snapshot = StructureDefinitionSnapshot.FromJson(generated.ExportStructure(TypeId).ToJson());
        // A shared ID for shape and coordinate would make the saved types ambiguous.
        // 形状と座標に同じ ID を付けると、保存する型を区別できない。
        Reject(() => generated.ExportStructure(t => t == typeof(int) ? "quantity" : "array"));

        var manual = StructureSchema.Define<InventoryGrid>("inventory-grid",
            b => b.GridValues<int[,], int>("Units", x => x.Units));
        var input = new InventoryGrid(new int[,] { { 4, 6 } });
        foreach (var schema in new[] { generated, manual, StructureSchema.From<InventoryGrid>("inventory-grid") })
        {
            Check(snapshot.Compare(schema.ExportStructure(TypeId)).Count == 0);
            var results = schema.RestoreSelection(saved).Read(input).Values.ToArray();
            Check(results[0].Value is IReadOnlyList<(int, int)> and [(0, 1), (0, 2)]);
            Check(results[1].Value is 6 && results[1].Path[^1].Key is IReadOnlyList<int> and [0, 1]);
        }
    }

    private static void Reject(Action action)
    {
        try { action(); }
        catch (ArgumentException) { return; }
        throw new InvalidOperationException("Expected ArgumentException.");
    }

    private static void Check(bool condition, [CallerArgumentExpression(nameof(condition))] string? expression = null)
    {
        if (!condition) throw new InvalidOperationException(expression);
    }
}
