using System.Collections.Immutable;
using System.Globalization;
using Immutive.StructuralView;

namespace Workflows;

internal static class Changes
{
    private sealed record OldSheet(Stop[] Stops, string Directions);
    private sealed record Sheet(Stop[] Stops, Route Route);
    private sealed record Stop([property: StructureSchemaKey] string Gate, int Cases, string OfficeNote);
    private sealed record Route(string[] Gates, HashSet<string> Permits, IReadOnlyDictionary<string, string> Signs);

    public static string Run(int input)
    {
        var schema = StructureSchema.From<Sheet>("delivery");
        var first = new Stop("W", 100, "Draft");
        var signs = ImmutableDictionary.Create<string, string>(StringComparer.Ordinal, StringComparer.OrdinalIgnoreCase)
            .Add("W", "West").Add("E", "East");
        var route = new Route(["W", "E"], ["E", "W"], signs);
        var before = new Sheet([first], route);
        var after = new Sheet([first with { Cases = input, OfficeNote = "Booked" }, new("E", 4, "Extra")], route);
        var total = RestoreLoad(schema, after);
        var itinerary = CheckRoute(schema.Read(after).Root, after.Stops);
        var advice = CheckSignImport(signs);
        var comparison = schema.Compare(before, after);

        // Number the driver's rows by position. Keep gate keys for matching and use the same units on both sides.
        // 運転手用は行番号で示す。照合はゲートのキーで行い、変更前後の単位をそろえる。
        var style = new StructureStyle
        {
            Culture = CultureInfo.InvariantCulture, UICulture = CultureInfo.InvariantCulture,
            Layout = new StructureLayout.Flat(StructureTableShape.Long) { ChangedSubtreeDepth = 1 }
        }.WithMember<Sheet>(nameof(Sheet.Stops), new() { CollectionDisplay = StructureCollectionDisplay.List })
            .WithMember<Stop>(nameof(Stop.OfficeNote), new() { Hidden = true })
            .WithMember<Stop>(nameof(Stop.Cases), new StructureItemStyle()
                .WithFormat<int>((n, c) => n.ToString(c) + (n == 1 ? " case" : " cases"), StructureSide.Both));
        var driver = comparison.ForDisplay(style);

        // Route each change to the right reviewer. The added stop includes an office-only note.
        // 変更ごとに確認の担当を決める。追加した配送先には事務所用のメモも含まれる。
        var visible = driver.Changes.Single(c => c.Visibility == StructureChangeVisibility.Visible);
        var partial = driver.Changes.Single(c => c.Visibility == StructureChangeVisibility.PartiallyVisible);
        var hidden = driver.Changes.Single(c => c.Visibility == StructureChangeVisibility.Hidden);
        string firstLoad = input == 1 ? "1 case" : $"{input} cases";
        if (visible.Before?.Text != "100 cases" || visible.After?.Text != firstLoad ||
            partial.Change.Kind != StructureChangeKind.Added || partial.Change.Path.LastSegment?.Key is not "E" ||
            hidden.Change.Path.LastSegment is not { Kind: StructurePathSegmentKind.Member, MemberId: nameof(Stop.OfficeNote) })
            throw new InvalidOperationException("Check the quantity, the added stop and the office note.");
        var ticket = driver.RenderMarkdown();
        if (!ticket.Contains($"| 0 | Cases | 100 cases | {firstLoad} |") ||
            !ticket.Contains("| 1 | Cases | *Missing* | 4 cases |") || ticket.Contains(nameof(Stop.OfficeNote)))
            throw new InvalidOperationException("Check the driver's stop numbers and loads.");
        string review = $"Office · confirm notes for {hidden.Change.Path[1].Key} and {partial.Change.Path[1].Key}.";
        return $"{itinerary} · {total} cases\n{ticket.TrimEnd()}\n\n{review}\n{advice}";
    }

    private static int RestoreLoad(StructureSchema<Sheet> schema, Sheet sheet)
    {
        // Free text became a route with ordered gates and a set of permits. The all-stops total must survive.
        // 道順の自由記述を、通過順のあるゲートと許可証の集合に移行。全配送先の合計は引き継ぐ。
        var old = StructureSchema.From<OldSheet>("delivery");
        var stops = old.GetRepeat<Stop>(nameof(OldSheet.Stops));
        var saved = old.Select(stops.All().Get(stops.Element.GetField(s => s.Cases))).ExportSelection();
        var diff = old.ExportStructure(t => t.Name).Compare(schema.ExportStructure(t => t.Name));
        var previous = diff.Single(d => d.Kind == StructureDefinitionChangeKind.Removed);
        var route = diff.Single(d => d.Kind == StructureDefinitionChangeKind.Added && d.After?.Kind == StructureFieldKind.Group);
        var contents = diff.Where(d => d.After?.ParentId == route.FieldId);
        if (previous.FieldId != old.GetField(s => s.Directions).Id ||
            route.FieldId != schema.GetFields().Single(f => f.MemberId == nameof(Sheet.Route)).Id ||
            !contents.Any(d => d.After?.Repetition == StructureRepeatKind.Sequence) ||
            !contents.Any(d => d.After?.Repetition == StructureRepeatKind.Set) ||
            saved.Fields.Single().Elements.Single().Kind != StructureSelectionKind.All)
            throw new InvalidOperationException("Review the new route definition and saved scope.");
        var quantities = schema.RestoreSelectionParts(saved).Read(sheet).Values.Select(v => (int)v.Value!).ToArray();
        if (!quantities.SequenceEqual(sheet.Stops.Select(s => s.Cases)))
            throw new InvalidOperationException("The load must include every stop, including additions.");
        return quantities.Sum();
    }

    private static string CheckRoute(StructureNode sheet, Stop[] stops)
    {
        // Follow the route order. Check permits by membership and look up the sign at each gate.
        // 道順に沿って通行許可を確認し、ゲートごとに標識の表記を引く。
        var route = sheet.Children.Single(n => n.GroupKind == StructureGroupKind.Object);
        var gates = route.Children.Single(n => n.GroupKind == StructureGroupKind.Sequence);
        var permits = route.Children.Single(n => n.GroupKind == StructureGroupKind.Set);
        var signs = route.Children.Single(n => n.GroupKind == StructureGroupKind.Map);
        string[] order = gates.Children.Select(n => (string)n.Value!).ToArray();
        if (!order.SequenceEqual(stops.Select(s => s.Gate)))
            throw new InvalidOperationException("Print the stops in gate order.");
        return string.Join(" → ", order.Select(gate =>
        {
            if (!permits.TryGetNode(StructurePath.Root.AppendKey(gate), out _) ||
                !signs.TryGetNode(StructurePath.Root.AppendKey(gate, StringComparer.Ordinal), out var sign) ||
                sign.Kind != StructureNodeKind.Scalar || sign.Value is not string name)
                throw new InvalidOperationException($"Check the permit and sign for gate {gate}.");
            return name;
        }));
    }

    private static string CheckSignImport(ImmutableDictionary<string, string> signs)
    {
        // Moving the same signs to an ordered dictionary changes the group kind and value comparison.
        // 同じ標識を順序付き辞書に移すと、グループの種類と値の照合規則が変わる。
        var schema = StructureSchema.From<IReadOnlyDictionary<string, string>>("signs");
        var imported = new OrderedDictionary<string, string>(StringComparer.Ordinal)
        {
            ["W"] = signs["W"], ["E"] = signs["E"]
        };
        var flags = schema.Compare(signs, imported).Changes.Single().PolicyChanges;
        if ((flags & StructureCollectionPolicyChange.Domain) == 0 ||
            (flags & StructureCollectionPolicyChange.ValueEquality) == 0 ||
            (flags & StructureCollectionPolicyChange.Ordering) != 0)
            throw new InvalidOperationException("Review the dictionary type and sign comparison rules.");

        // Reversing rows is a reorder, distinct from a change in ordering policy. Test a real reprint.
        // 行の逆転と順序規則の変更を区別する。再印刷で順序と大文字小文字を変えて確かめる。
        var reprint = new OrderedDictionary<string, string>(StringComparer.Ordinal)
        {
            ["E"] = signs["E"], ["W"] = signs["W"].ToUpperInvariant()
        };
        var edits = schema.Compare(imported, reprint).Changes;
        var spelling = edits.Single(c => c.Kind == StructureChangeKind.Modified);
        if (schema.Compare(signs, signs.Clear().AddRange(reprint)).HasChanges ||
            edits.Single(c => c.Kind == StructureChangeKind.Reordered).AfterOrder is not ["E", "W"])
            throw new InvalidOperationException("Check the order and letter case on the reprinted signs.");
        return $"Hold sign import · a reprint would flag both row order and {spelling.Before!.Value} → {spelling.After!.Value}.";
    }
}
