using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading.Tasks;
using Immutive.StructuralView;

namespace GeneratedSample;

[GenerateStructureSchema("warehouse")]
public sealed record Warehouse(int[,]? Stock, Rack[] Racks, Shelf?[,,] Locations, int[,,,] Heights);
public sealed record Rack(int[,] Stock);
public sealed record Shelf(int Count);

[Flags]
public enum Delivery : sbyte
{
    None = 0,
    [StructureDisplayName("追跡")] Tracked = 1,
    [StructureDisplayName("冷凍")] Frozen = sbyte.MinValue
}

[Flags]
public enum Status : long { High = long.MinValue }

[GenerateStructureSchema("shipment")]
public sealed record Shipment(Delivery Options, Delivery? Optional, Status Status, Dictionary<Delivery, int> Totals);

[GenerateStructureSchema("routes")]
public sealed record Routes(Delivery?[] Stops, Dictionary<int, Delivery> ByZone, Delivery[,] Options, HashSet<Delivery> Sets);

[GenerateStructureSchema("preferences")]
public sealed record Preferences(Delivery?[] Options);

[GenerateStructureSchema("parts")]
public sealed record Part([property: StructureSchemaKey] int Id, int Quantity, AssemblyPlan? Assembly);
public sealed record AssemblyPlan(Part Component, Part[] Parts, Dictionary<int, Part> Alternatives)
{
    public Part?[,] GridOf { get; init; } = new Part?[0, 0];
}

[GenerateStructureSchema("choices")]
public sealed record Choices([property: StructureSchemaScalar] Delivery? Packed, Cost Fixed,
    [property: StructureSchemaStructure] Cost Expanded, Cost[] Fees);

[StructureSchemaScalar]
public sealed record Cost(int Amount);

[StructureSchemaScalar]
public sealed record Rate([property: StructureSchemaKey] int Code, decimal Amount);

[GenerateStructureSchema("basket")]
public sealed record Basket(Rate[] Items);

[GenerateStructureSchema("by-category")]
public sealed record Categories(
    [property: StructureDisplay(CollectionDisplay = StructureCollectionDisplay.List)] IReadOnlyList<Rate> Rates,
    Dictionary<string, Rate> RatesByName,
    Rate[,] Matrix);

[GenerateStructureSchema("entries")]
public sealed record Entries(Line[] Lines, NewLine New, (int A, int B) Pair, (int A, int B)[] Pairs, Fees[] Fees);
public class BaseLine(int id)
{
    [StructureSchemaKey] public int Id => id;
    public virtual int Price => 0;
}
public sealed class Line(int id) : BaseLine(id)
{
    internal new int Id => 99;
    public override int Price => base.Id * 100;
}
public sealed class NewLine(int id) : BaseLine(0)
{
    public new int Id => id;
}
[StructureSchemaScalar]
public sealed class Fees(int id) : BaseLine(id)
{
    internal new int Id => 99;
}

[GenerateStructureSchema("stock")]
public sealed record Stock(ImmutableArray<ImmutableArray<int>> Frozen, IReadOnlyList<IReadOnlyList<int>> Listed,
    List<List<int>> Batches, int[][] Jagged, List<int[][]> Warehouses, Line[][] Lines);

public sealed class Prices : List<int>;
[GenerateStructureSchema("sheet")]
public sealed record PriceSheet(Prices Items, Ignored Notes, [property: StructureSchemaScalar] object Tag);
public sealed record Ignored([property: StructureSchemaIgnore] int Code);

public static class Probe
{
    public static void Run()
    {
        CheckGrid();
        CheckFlags();
        CheckCollections();
        CheckParts();
        CheckChoices();
        CheckScalarKeys();
        CheckEffectiveMembers();
        CheckNestedSequences();
    }

    private static void CheckNestedSequences()
    {
        var fields = Stock.StructureFields;
        var before = new Stock([[1]], [[1]], [[1]], [[1]], [[[1]]], [[new(1)]]);
        var after = new Stock([[2]], [[2]], [[2]], [[2]], [[[2]]], [[new(1)]]);
        var generated = Stock.StructureSchema;
        var reflection = StructureSchema.From<Stock>("stock");
        var saved = generated.Select(fields.Frozen.ByIndex(0).ByIndex(0), fields.Listed.All().ByIndex(0),
            fields.Jagged.All().All(), fields.Batches.ByIndex(0).All(), fields.Warehouses.All().All().All(),
            fields.Lines.ByIndex(0).ByKey(1).Price).SaveSelection();

        foreach (var current in new[] { generated, reflection })
        {
            var read = current.Read(before).Values;
            Check(read.Select(value => value.Path.ToString()).SequenceEqual([
                "$.Batches[0][0]", "$.Frozen[0][0]", "$.Jagged[0][0]", "$.Lines[0][1].Id",
                "$.Lines[0][1].Price", "$.Listed[0][0]", "$.Warehouses[0][0][0]"]));
            var changes = current.Compare(before, after).Changes.ToArray();
            Check(changes.Length == 5 && changes.All(c =>
                c is { Kind: StructureChangeKind.Modified, Before.Value: 1, After.Value: 2 }));
            var restored = current.RestoreSelection(saved);
            Check(restored.SaveSelection() == saved);
            Check(restored.Read(after).Values.OrderBy(v => v.SelectionIndex).Select(v => v.Value)
                .SequenceEqual(new object[] { 2, 2, 2, 2, 2, 100 }));
            Check(restored.Compare(before, after).Changes.Count() == 5);
            var larger = before with { Batches = [new List<int>(100) { 1 }] };
            Check(!current.Compare(before, larger).Changes.Any());
            var line = new Line(2);
            var original = before with { Lines = [[before.Lines[0][0], line]] };
            var swapped = before with { Lines = [[line, before.Lines[0][0]]] };
            Check(current.Compare(original, swapped).Changes.Single().Kind == StructureChangeKind.Reordered);
            var empty = before with { Batches = [[]] };
            Check(current.Compare(empty, before).Changes.Single().Kind == StructureChangeKind.Added);
            Check(current.Compare(before, empty).Changes.Single().Kind == StructureChangeKind.Removed);
            Check(restored.Read(before with { Frozen = [[]] }).Values.Single(v => v.SelectionIndex == 0).Status ==
                StructureValueStatus.Missing);
            Check(!restored.Read(empty).Values.Any(v => v.SelectionIndex == 3));
        }

        var sequence = StructureSchema.SequenceValues<List<int>, int>("batch", out var quantities);
        StructureRepeat<Stock, List<int>> batches = null!;
        var manual = StructureSchema.Define<Stock>("stock", builder =>
            batches = builder.Repeat(nameof(Stock.Batches), stock => stock.Batches, sequence));
        var item = batches.ByIndex(0).Repeat(quantities).ByIndex(0).Get(quantities.Element.GetField<int>());
        var settings = manual.Select(item).SaveSelection();
        Check(generated.Select(fields.Batches.ByIndex(0).ByIndex(0)).SaveSelection() == settings);
        foreach (var source in new[] { generated, reflection, manual })
            Check(source.RestoreSelection(settings).Compare(before, after).Changes.Single().After?.Value is 2);

        var oldSheet = new PriceSheet([1, 2], new(1), 1);
        var newSheet = new PriceSheet([1, 3], new(2), 2);
        foreach (var source in new[] { PriceSheet.StructureSchema, StructureSchema.From<PriceSheet>("sheet") })
            Check(source.Compare(oldSheet, newSheet).Changes.Select(c => c.Path.ToString())
                .SequenceEqual(["$.Items[1]", "$.Tag"]));
    }

    private static void CheckEffectiveMembers()
    {
        var before = new Entries([new(1), new(2)], new(3), (1, 2), [(1, 2)], [new(1), new(2)]);
        var after = before with { Lines = [before.Lines[1], before.Lines[0]], New = new(4), Pair = (1, 3), Pairs = [(1, 3)] };
        var fields = Entries.StructureFields;
        var selected = Entries.StructureSchema.Select(fields.Lines.ByKey(2).Price, fields.New.Id,
            fields.Pair.Item2, fields.Pairs.ByIndex(0).Item2, fields.Fees.ByKey(1));
        var saved = selected.SaveSelection();
        foreach (var schema in new[] { Entries.StructureSchema, StructureSchema.From<Entries>("entries") })
        {
            var read = schema.Read(before).Values.ToArray();
            Check(read.Length == 12);
            var observed = schema.Compare(before, after).Changes.ToDictionary(c => c.Path.ToString());
            Check(observed.Count == 4 && observed["$.Lines"].Kind == StructureChangeKind.Reordered);
            Check(observed["$.New.Id"] is { Kind: StructureChangeKind.Modified, Before.Value: 3, After.Value: 4 });
            foreach (var path in new[] { "$.Pair.Item2", "$.Pairs[0].Item2" })
                Check(observed[path] is { Kind: StructureChangeKind.Modified, Before.Value: 2, After.Value: 3 });
            var restored = schema.RestoreSelection(saved);
            var values = restored.Read(after).Values.OrderBy(value => value.SelectionIndex).Select(value => value.Value).ToArray();
            Check(values is [200, 4, 3, 3, Fees] && ReferenceEquals(values[4], before.Fees[0]));
            Check(restored.Compare(before, after).Changes.Count() == 3);
        }
    }

    private static void CheckGrid()
    {
        var stock = (int[,])Array.CreateInstance(typeof(int), [2, 3], [-2, 4]);
        stock[-2, 5] = 17;
        var updated = (int[,])stock.Clone();
        updated[-2, 5] = 18;
        updated[-1, 4] = 99;
        var locations = new Shelf?[1, 1, 2];
        locations[0, 0, 1] = new Shelf(7);
        var before = new Warehouse(stock, [new Rack(stock)], locations, new int[1, 1, 1, 1]);
        var after = before with { Stock = updated };
        var fields = Warehouse.StructureFields;
        var schema = Warehouse.StructureSchema;
        var selected = schema.Select(fields.Stock.Cells.ByCoordinate(-2, 5));
        var saved = selected.SaveSelection();
        var reflection = StructureSchema.From<Warehouse>("warehouse");
        var restored = reflection.RestoreSelection(saved);
        Check(restored.SaveSelection() == saved);
        Check(schema.RestoreSelection(restored.SaveSelection()).Read(before).Values.Single().Value is 17);
        foreach (var current in new[] { selected, restored })
        {
            var value = current.Read(before).Values.Single();
            Check(value.Value is 17 && value.Path[^1].Key is IReadOnlyList<int> and [-2, 5]);
            Check(current.Compare(before, after).Changes.Single().After?.Value is 18);
            Check(current.Read(before with { Stock = null }).Values.Single().Status == StructureValueStatus.NullAncestor);
            Check(current.Read(before with { Stock = new int[1, 1] }).Values.Single().Status == StructureValueStatus.Missing);
        }
        var axes = schema.Select(fields.Stock.Shape).Read(before).Values.Single();
        Check(axes.Value is IReadOnlyList<(int, int)> and [(-2, 2), (4, 3)]);
        Check(!schema.Select(fields.Stock.Cells.All()).Read(before with { Stock = new int[0, 4] }).Values.Any());
        Check(schema.Select(fields.Racks.ByIndex(0).Stock.Cells.ByCoordinate(-2, 5)).Read(before).Values.Single().Value is 17);
        Check(schema.Select(fields.Locations.Cells.ByCoordinate(0, 0, 1).Count).Read(before).Values.Single().Value is 7);
        Check(schema.Select(fields.Locations.Cells.ByCoordinate(0, 0, 0).Count).Read(before).Values.Single().Status ==
            StructureValueStatus.NullAncestor);
        Check(schema.Select(fields.Heights.Cells.ByCoordinate(0, 0, 0, 0)).Read(before).Values.Single().Value is 0);
        Check(schema.Read(before).RenderMarkdown() == reflection.Read(before).RenderMarkdown());
        Reject<ArgumentException>(() => schema.Select(fields.Stock.Cells.ByCoordinate(0)));
    }

    private static void CheckFlags()
    {
        var options = Delivery.Frozen | Delivery.Tracked | (Delivery)4;
        var before = new Shipment(options, null, Status.High, new() { [options] = 1 });
        var after = before with { Options = Delivery.Frozen | Delivery.Tracked };
        var fields = Shipment.StructureFields;
        var schema = Shipment.StructureSchema;
        var reflection = StructureSchema.From<Shipment>("shipment");
        var selected = schema.Select(fields.Options.All());
        var saved = selected.SaveSelection();
        foreach (var current in new[] { selected, reflection.RestoreSelection(saved), schema.RestoreSelection(saved) })
        {
            Check(current.Read(before).Values.Select(x => x.Value).SequenceEqual(
                new object[] { Delivery.Tracked, (Delivery)4, Delivery.Frozen }));
            Check(!current.Read(before with { Options = 0 }).Values.Any());
            var change = current.Compare(before, after).Changes.Single();
            Check(change.Kind == StructureChangeKind.Removed && change.Before?.Value is (Delivery)4);
        }
        Check(schema.Select(fields.Options.ByKey(Delivery.Frozen)).Read(before).Values.Single().Value is Delivery.Frozen);
        Check(schema.Select(fields.Status.All()).Read(before).Values.Single().Value is Status.High);
        Check(schema.Select(fields.Optional.All()).Read(before).Values.Single().Status == StructureValueStatus.NullAncestor);
        Check(!schema.Select(fields.Optional.All()).Read(before with { Optional = 0 }).Values.Any());
        Check(schema.Select(fields.Totals.ByKey(options)).Read(before).Values.Single().Value is 1);
        var text = schema.Read(before).RenderMarkdown();
        Check(text.Contains("冷凍", StringComparison.Ordinal) && text == reflection.Read(before).RenderMarkdown());
        var frozen = schema.Select(fields.Options.ByKey(Delivery.Frozen)).SaveSelection();
        Check(reflection.RestoreSelection(frozen).Read(before).Values.Single().Value is Delivery.Frozen);
    }

    private static void CheckCollections()
    {
        var options = Delivery.Frozen | Delivery.Tracked;
        var prefs = Preferences.StructureSchema.Select(Preferences.StructureFields.Options.ByIndex(0).All());
        Check(prefs.Read(new Preferences([options])).Values.Count() == 2);
        var input = new Routes([options, null], new() { [2] = options }, new[,] { { options } }, [options]);
        var fields = Routes.StructureFields;
        var schema = Routes.StructureSchema;
        var reflection = StructureSchema.From<Routes>("routes");
        var selected = schema.Select(fields.Stops.ByIndex(0).All(), fields.ByZone.ByKey(2).All(),
            fields.Options.Cells.ByCoordinate(0, 0).All(), fields.Sets.All().All());
        var restored = reflection.RestoreSelection(selected.SaveSelection());
        foreach (var result in new[] { selected.Read(input), restored.Read(input) })
        {
            Check(result.Values.Count() == 8);
            Check(result.Values.Count(v => v.Value is Delivery.Tracked) == 4);
        }
        Check(schema.Select(fields.Stops.ByIndex(1).All()).Read(input).Values.Single().Status == StructureValueStatus.NullAncestor);
        Check(schema.Select(fields.Sets.ByKey(options).ByKey(Delivery.Tracked)).Read(input).Values.Single().Value is Delivery.Tracked);
        Check(schema.Read(input).RenderMarkdown() == reflection.Read(input).RenderMarkdown());
    }

    private static void CheckParts()
    {
        var leaf = new Part(2, 5, null);
        var before = new Part(1, 2, new(leaf, [leaf], new() { [7] = leaf }) { GridOf = new[,] { { leaf } } });
        var after = before with { Assembly = before.Assembly! with { Component = leaf with { Quantity = 3 } } };
        Parallel.For(0, 10, _ =>
        {
            var nested = Part.StructureFields.Assembly.Component.Quantity;
            Check(Part.StructureSchema.Select(nested).Read(before).Values.Single().Value is 5);
        });
        var schema = Part.StructureSchema;
        Check(schema.IsRecursive);
        var fields = Part.StructureFields.Assembly;
        var selected = schema.Select(fields.Component.Quantity);
        var saved = selected.SaveSelection();
        var reflection = StructureSchema.From<Part>("parts");
        foreach (var current in new[] { selected, reflection.RestoreSelection(saved), schema.RestoreSelection(saved) })
        {
            Check(current.Read(leaf).Values.Single().Status == StructureValueStatus.NullAncestor);
            Check(current.Compare(before, after).Changes.Single().After?.Value is 3);
        }
        Check(schema.Select(fields.Parts.ByKey(2).Quantity).Read(before).Values.Single().Value is 5);
        Check(schema.Select(fields.GridOf.Cells.ByCoordinate(0, 0).Quantity).Read(before).Values.Single().Value is 5);
        Check(schema.GetDescendants(maxDepth: 3).Any(item => item.MemberId == "Quantity"));
        Check(schema.Select(fields.Alternatives.ByKey(7).Quantity).Read(before).Values.Single().Value is 5);
        Check(schema.Read(before).RenderMarkdown() == reflection.Read(before).RenderMarkdown());

        // 入力の循環だけは契約違反。経路をたどった時点で拒否する。
        // A recursive definition is valid. Traversing a cycle in the input must fail.
        var loop = new Part[1];
        var cyclic = new Part(1, 2, new(leaf, loop, new()));
        loop[0] = cyclic;
        Reject<InvalidOperationException>(() => schema.Read(cyclic).RenderMarkdown());
    }

    private static void CheckChoices()
    {
        var before = new Choices(Delivery.Frozen | Delivery.Tracked, new(5), new(7), [new(9)]);
        var fields = Choices.StructureFields;
        var schema = Choices.StructureSchema;
        var selected = schema.Select(fields.Packed, fields.Fixed, fields.Expanded.Amount, fields.Fees.ByIndex(0));
        var values = selected.Read(before).Values.OrderBy(x => x.SelectionIndex).Select(x => x.Value).ToArray();
        Check(values is [Delivery, Cost(5), 7, Cost(9)]);
        var changes = selected.Compare(before, before with { Packed = Delivery.Tracked }).Changes;
        Check(changes.Single() is { Kind: StructureChangeKind.Modified, After.Value: Delivery.Tracked });
        var reflection = StructureSchema.From<Choices>("choices");
        var restored = reflection.RestoreSelection(selected.SaveSelection());
        Check(selected.Read(before).RenderMarkdown().Contains("冷凍", StringComparison.Ordinal));
        Check(selected.Read(before).RenderMarkdown() == restored.Read(before).RenderMarkdown());
        Check(schema.Read(before).RenderMarkdown() == reflection.Read(before).RenderMarkdown());
    }

    private static void CheckScalarKeys()
    {
        var before = new Basket([new Rate(7, 12), new Rate(9, 8)]);
        var after = new Basket([before.Items[1], before.Items[0]]);
        var generated = Basket.StructureSchema;
        var reflection = StructureSchema.From<Basket>("basket");
        var manual = StructureSchema.Define<Basket>("basket", builder =>
            builder.RepeatValues<Rate[], Rate, int>(nameof(Basket.Items), x => x.Items, rate => rate.Code));
        var items = Basket.StructureFields.Items;
        var selected = generated.Select(items.ByKey(7));
        var saved = selected.SaveSelection();
        var changed = new Basket([before.Items[1], new Rate(7, 14)]);
        foreach (var current in new[] { generated, reflection, manual })
        {
            var list = current.GetFields().Single();
            Check(list.Repetition == StructureRepeatKind.KeyedSequence && list.KeyType == typeof(int));
            Check(current.GetFields(list).Single().Kind == StructureFieldKind.Scalar);
            Check(current.Compare(before, after).Changes.Single().Kind == StructureChangeKind.Reordered);
            var restored = current.RestoreSelection(saved);
            Check(restored.SaveSelection() == saved);
            Check(restored.Read(after).Values.Single().Value is Rate(7, 12));
            Check(!restored.Compare(before, after).Changes.Any());
            Check(restored.Compare(before, changed).Changes.Single() is
                { Kind: StructureChangeKind.Modified, Before.Value: Rate(7, 12), After.Value: Rate(7, 14) });
            Check(restored.Read(new Basket([])).Values.Single().Status == StructureValueStatus.Missing);
            var duplicate = new Basket([before.Items[0], new Rate(7, 14)]);
            Reject<ArgumentException>(() => restored.Read(duplicate).Values.ToArray());
        }
        var rates = reflection.GetRepeat<Rate>("Items");
        var fromReflection = reflection.Select(rates.ByKey(7).Get(rates.Element.GetField<Rate>())).SaveSelection();
        Check(generated.RestoreSelection(fromReflection).Read(after).Values.Single().Value is Rate(7, 12));
        Check(generated.Select(items.All()).Compare(before, after).Changes.Single().Kind == StructureChangeKind.Reordered);
        Check(generated.Select(items.Where(rate => rate.Amount < 10)).Read(before).Values.Single().Value is Rate(9, 8));

        var data = new Categories(before.Items, new() { ["first"] = before.Items[0] }, new[,] { { before.Items[0] } });
        var fields = Categories.StructureFields;
        var all = Categories.StructureSchema.Select(fields.Rates.ByKey(7), fields.RatesByName.ByKey("first"),
            fields.Matrix.Cells.ByCoordinate(0, 0));
        Check(all.Read(data).Values.Count(value => value.Value is Rate(7, 12)) == 3);
        Check(Categories.StructureSchema.Read(data).RenderMarkdown() ==
            StructureSchema.From<Categories>("by-category").Read(data).RenderMarkdown());
    }

    private static void Reject<TException>(Action action) where TException : Exception
    {
        try { action(); }
        catch (TException) { return; }
        throw new InvalidOperationException(typeof(TException).Name);
    }

    private static void Check(bool condition, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(condition))] string? expression = null)
    {
        if (!condition) throw new InvalidOperationException(expression);
    }
}
