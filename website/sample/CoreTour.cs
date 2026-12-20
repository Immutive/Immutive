using System.Globalization;
using System.Runtime.CompilerServices;
using Immutive.StructuralView;

namespace Basics;

internal static class CoreTour
{
    internal static void Run(TextWriter? output = null)
    {
        // <snippet coreStart>
        var point = StructureSchema.Define<(int X, int Y)>("point", b =>
        {
            b.Scalar("x", p => p.X);
            b.Scalar("y", p => p.Y);
        });
        var diff = point.Compare((10, 1), (15, 1));
        var change = diff.Changes.Single();
        // </snippet>
        Check(change is { Kind: StructureChangeKind.Modified, Before.Value: 10, After.Value: 15 });
        Check(change.Path.LastSegment?.MemberId == "x");
        output?.WriteLine($"{change.Path.LastSegment?.MemberId}: {change.Before?.Value} -> {change.After?.Value}");

        // <snippet coreAudit>
        static string TypeId(Type type) =>
            type == typeof(int) ? "int32" : throw new NotSupportedException();
        var x = point.GetField<int>("x");
        var pixels = point.WithContract(x, new(unitId: "px"));
        var stored = pixels.ExportStructure(TypeId).ToJson();
        var millimetres = point.WithContract(x, new(unitId: "mm"));
        var previous = StructureDefinitionSnapshot.FromJson(stored);
        var mismatch = previous.Compare(millimetres.ExportStructure(TypeId)).Single();
        // </snippet>
        Check(mismatch is { Kind: StructureDefinitionChangeKind.Modified,
            Before.UnitId: "px", After.UnitId: "mm" });
        Check(previous.Compare(pixels.ExportStructure(TypeId)).Count == 0);
        output?.WriteLine($"Unit: {mismatch.Before?.UnitId} -> {mismatch.After?.UnitId}");

        var (before, after) = Basic.Inputs(keepB: false);
        ExternalPoint(output);
        Position(output, before);
        Metrics(output, before, after);
        Picker(output, before, after);
        Threshold(output, before, after);
        Matching(output, before);
        ValueStates(output);
        Output(output, before, after);
        Count(output, before, after);
    }

    private static void ExternalPoint(TextWriter? output)
    {
        // <snippet coreExternal>
        var original = StructureSchema.From<Point>("coordinates");
        var extended = original.Extend(b =>
            b.Scalar("sum", p => p.X + p.Y));
        var sum = extended.GetField<int>("sum");
        var total = extended.Select(sum).Read(new Point(10, 1)).Values.Single();
        // </snippet>
        Check(original.GetFields().Select(f => f.MemberId).ToHashSet().SetEquals(["X", "Y"]));
        Check(extended.GetFields().Count() == 3);
        Check(total is { Status: StructureValueStatus.Present, Value: 11 });
        output?.WriteLine($"Point.X + Point.Y: {total.Value}");
    }

    private static void Position(TextWriter? output, Data before)
    {
        var reversed = before with { Items = [.. before.Items.Reverse()] };
        // <snippet corePosition>
        var slots = StructureSchema.From<Data>("slots", rules =>
            rules.For<Item>().Positional());
        var list = slots.GetRepeat<Item>(nameof(Data.Items));
        var id = list.Element.GetField(i => i.Id);
        var first = slots.Select(list.ByIndex(0).Get(id));
        var occupant = first.Compare(before, reversed).Changes.Single();
        // </snippet>
        Check(occupant is { Kind: StructureChangeKind.Modified, Before.Value: "A", After.Value: "B" });
        var move = Data.StructureSchema.Compare(before, reversed).Changes.Single();
        Check(move.Kind == StructureChangeKind.Reordered);
        Check(move.BeforeOrder is ["A", "B"] && move.AfterOrder is ["B", "A"]);
        output?.WriteLine($"First ID: {occupant.Before?.Value} -> {occupant.After?.Value}. By key: {move.Kind}");
    }

    private static void Metrics(TextWriter? output, Data before, Data after)
    {
        // <snippet coreMetrics>
        var items = Data.StructureFields.Items;
        var metrics = Data.StructureSchema.ExtendAll<Item, int>(
            "metrics", "sum", i => i.Position.X + i.Position.Y,
            out var sum, contract: new(calculationId: "x-plus-y/v1"));
        var selected = metrics.Select(items.ByKey("A").Get(sum));
        var delta = selected.Compare(before, after).Changes.Single();
        // </snippet>
        Check(delta is { Before.Value: 11, After.Value: 16 });
        Check(metrics.TryGetField(delta, out var field) && field.Contract?.CalculationId == "x-plus-y/v1");
        Check(!Data.StructureSchema.GetDescendants().Any(f => f.MemberId == "sum"));
        output?.WriteLine($"A.X + A.Y: {delta.Before?.Value} -> {delta.After?.Value}");
    }

    private static void Picker(TextWriter? output, Data before, Data after)
    {
        // <snippet corePicker>
        var schema = Data.StructureSchema;
        var items = schema.GetFields().Single();
        var choice = schema.GetDescendants(items)
            .Single(f => f.MemberId == nameof(Point.X));
        var saved = (choice.SchemaId, choice.Id, Key: "A");

        if (!schema.TryGetField(saved.SchemaId, saved.Id, out var column))
            throw new InvalidOperationException("Choose a column again.");
        var request = schema.GetSelection(column,
            StructureElementSelector.ByKey(items, saved.Key));
        var selected = schema.Select(request);
        var value = selected.Read(before).Values.Single();
        // </snippet>
        Check(value is { Value: 10, Status: StructureValueStatus.Present });
        Check(!schema.TryGetField(saved.SchemaId, "retired", out _));

        // <snippet corePath>
        var path = value.Path;
        var found = selected.Read(after).TryGetNode(path, out var node);
        var parts = selected.ExportSelection();
        var reopened = schema.RestoreSelectionParts(parts);
        var current = reopened.Read(after).Values.Single();
        // </snippet>
        Check(found && node?.Value is 15);
        Check(current.Value is 15 && current.Path.Equals(path));
        Check(path.Parent is { } parent && parent.Concat(path.RelativeTo(parent)).Equals(path));
        Check(!selected.Read(new Data([])).TryGetNode(path, out _));
        output?.WriteLine($"A.X: {value.Value} -> {current.Value}");
    }

    private static void Threshold(TextWriter? output, Data before, Data after)
    {
        // <snippet coreThreshold>
        var items = Data.StructureFields.Items;
        var low = items.Where(items.Position.X, x => x < 15);
        var selected = Data.StructureSchema.Select(low.Position.X);
        var original = selected.Read(before);
        var revised = selected.Read(after);
        var diff = selected.CompareTrees(original, revised);
        // </snippet>
        Check(original.Values.Single().Value is 10 && !revised.Values.Any());
        Check(diff.Changes.Single() is { Kind: StructureChangeKind.Modified, Before.Value: 10, After.Value: 15 });
        Check(diff.After.TryGetNode(original.Values.Single().Path, out var node) && node.Value is 15);
        try
        {
            _ = selected.SaveSelection();
            throw new InvalidOperationException("Unexpected predicate serialization.");
        }
        catch (NotSupportedException) { }
        try
        {
            _ = selected.CompareTrees(original, diff.After);
            throw new InvalidOperationException("A comparison side was accepted as a standalone read.");
        }
        catch (ArgumentException) { }
        output?.WriteLine($"X < 15: {original.Values.Count()} -> {revised.Values.Count()} ({diff.Changes.Single().Kind})");
    }

    private static void Matching(TextWriter? output, Data before)
    {
        // <snippet coreMatch>
        var lower = new Data([before.Items[0] with { Id = "a" }, before.Items[1]]);
        var relaxed = StructureSchema.From<Data>("labels", rules =>
            rules.For<Item>().KeyMember(i => i.Id,
                StringComparer.OrdinalIgnoreCase, "id/v1"));
        var rename = relaxed.Compare(before, lower).Changes.Single();
        var folded = relaxed.Transform(relaxed.GetRepeat<Item>("Items"),
            row => row.WithComparer(row.GetField(i => i.Id),
                StringComparer.OrdinalIgnoreCase, "text/v1"));
        var changed = folded.Compare(before, lower).HasChanges;
        // </snippet>
        Check(rename is { Kind: StructureChangeKind.Modified, Before.Value: "A", After.Value: "a" });
        Check(!changed);
        var strict = Data.StructureSchema.Compare(before, lower).Changes.ToArray();
        Check(strict.Length == 2 && strict.Any(c => c.Kind == StructureChangeKind.Removed)
            && strict.Any(c => c.Kind == StructureChangeKind.Added));
        output?.WriteLine($"A -> a: {strict.Length} changes, {rename.Kind}, HasChanges = {changed}");
    }

    private static void ValueStates(TextWriter? output)
    {
        // <snippet coreState>
        var reading = StructureSchema.Define<StructureReportValue<int>>(
            "sensor", b => b.Scalar("reading", r => r));
        var error = new StructureReportValue<int>.Error("OFFLINE");
        var online = new StructureReportValue<int>.Value(0);
        var diff = reading.Compare(error, online);
        var old = diff.Before.Values.Single();
        var recovered = old.Value is StructureReportValue<int>.Error
            && diff.After.Values.Single().Value is StructureReportValue<int>.Value;
        // </snippet>
        Check(recovered && old.Status == StructureValueStatus.Present);
        Check(diff.Changes.Single().Kind == StructureChangeKind.Modified);
        var pending = new StructureReportValue<int>.Unavailable("WAIT");
        var text = new StructureReportValue<int>.Text("0");
        Check(reading.Read(pending).Values.Single() is
            { Status: StructureValueStatus.Present, Value: StructureReportValue<int>.Unavailable });
        Check(reading.Compare(text, online).ForDisplay(new()).After.Values.Single().HasDisplayCollision);
        output?.WriteLine($"Sensor: {old.Status}, recovered = {recovered}");
    }

    private static void Output(TextWriter? output, Data before, Data after)
    {
        var diff = Data.StructureSchema.Compare(before, after);
        // <snippet coreTables>
        var view = diff.ForDisplay(new StructureStyle
        {
            Culture = CultureInfo.InvariantCulture,
            UICulture = CultureInfo.GetCultureInfo("en"),
            NumberFormat = "D3"
        });
        var wide = new StructureLayout.Flat(StructureTableShape.Wide);
        var table = view.RenderMarkdown(wide);
        var tree = view.After.RenderJson(new StructureLayout.Tree());
        using var writer = new StringWriter();
        view.WriteHtml(writer, wide with { InlineValues = false });
        // </snippet>
        output?.WriteLine(table);
        Check(table.Contains("010") && table.Contains("015") && table.Contains("025"));
        Check(tree.Contains("015") && !tree.Contains("010"));
        Check(writer.ToString().Contains("<table>") && writer.ToString().Contains("015"));

        // <snippet coreHide>
        var xB = Data.StructureFields.Items.ByKey("B").Position.X;
        var selected = Data.StructureSchema.Select(xB);
        var location = selected.Read(before).Values.Single().Path;
        var compact = diff.ForDisplay(new StructureStyle { HiddenPaths = [location] });
        var visible = compact.Changes.Where(c =>
            c.Visibility == StructureChangeVisibility.Visible).ToArray();
        // </snippet>
        Check(compact is { ChangeCount: 2, HiddenChangeCount: 1 });
        Check(visible is [{ Change.Before.Value: 10, Change.After.Value: 15 }]);
        var hidden = compact.Changes.Single(c => c.Visibility == StructureChangeVisibility.Hidden);
        Check(hidden.Change is { Before.Value: 20, After.Value: 25 } && hidden.Change.Path.Equals(location));
        var xA = Data.StructureFields.Items.ByKey("A").Position.X;
        var onlyA = Data.StructureSchema.Select(xA).Compare(before, after).Changes.Single();
        Check(onlyA.Path.Equals(visible.Single().Change.Path));
        var hideA = diff.ForDisplay(new StructureStyle { HiddenPaths = [onlyA.Path] });
        Check(hideA is { ChangeCount: 2, HiddenChangeCount: 1 });
        Check(hideA.Changes.Single(c => c.Visibility == StructureChangeVisibility.Visible).Change.After?.Value is 25);
        output?.WriteLine($"Hidden: {compact.HiddenChangeCount} of {compact.ChangeCount}");
    }

    // <snippet coreVisitor>
    private struct Counter : IStructureChangeVisitor
    {
        public int Total { get; private set; }

        public bool Modified<T>(in StructureVisitPath path, T before, T after)
        {
            Total++;
            return true;
        }

        public bool Structural(StructureChange change)
        {
            Total++;
            return true;
        }
    }
    // </snippet>

    private static void Count(TextWriter? output, Data before, Data after)
    {
        // <snippet coreCount>
        var counter = new Counter();
        bool complete = Data.StructureSchema.VisitChanges(before, after, ref counter);
        // </snippet>
        Check(complete && counter.Total == 2);
        output?.WriteLine($"Visited: {counter.Total}");
        var shorter = new Data([after.Items[0]]);
        counter = new Counter();
        Check(Data.StructureSchema.VisitChanges(before, shorter, ref counter) && counter.Total == 2);
    }

    private static void Check(bool passed, [CallerArgumentExpression(nameof(passed))] string? reason = null)
    {
        if (!passed) throw new InvalidOperationException($"Core guide check failed: {reason}");
    }
}
