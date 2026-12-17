using System.Globalization;
using OrderExample;
using Playground.Core;

CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
CheckReview();
CheckStructure();
CheckSelection();
CheckFilter();
CheckEvaluation();
CheckEditor();
Console.WriteLine("Playground order checks passed. / 注文の選択・比較・再表示を確認しました。");

static void CheckReview()
{
    var demo = new Workshop();
    var report = demo.Render();
    Require(report.ChangeCount == 2 && report.Rows is
        [
            { Name: "Shipping fee", LineId: null, Before: "1,200.00", After: "1,500.50", Kind: "Modified" },
            { Name: "Unit price", LineId: 7, Before: "100", After: "50", Kind: "Modified" },
            { Name: "Subtotal", LineId: 7, Before: "100", After: "100", Kind: "Unchanged" }
        ], "The official three-field selection should yield two changes.");

    var fields = Order.StructureFields;
    var line = fields.Lines.ByKey(7);
    var expected = Order.StructureSchema.Select(fields.Shipping.Cost, line.UnitPrice, line.Subtotal);
    Require(demo.Save() == expected.SaveSelection() &&
        report.Code.Contains("lines.ByKey(7)") && report.Code.Contains("fields.Shipping.Cost, line.UnitPrice, line.Subtotal"),
        "The code and the saved selection should follow the sample.");

    Require(Workshop.FieldNames("ja-JP") == new FieldLabels("送料", "単価", "数量", "小計") &&
        Workshop.FieldNames("en") == new FieldLabels("Shipping fee", "Unit price", "Quantity", "Subtotal"),
        "The picker should use the localized field names.");
    var flat = demo.Render("ja", "de-DE");
    var tree = demo.Render("ja-JP", "ja-JP", Layout.Tree);
    var grouped = demo.Render("en-US", "de-DE", Layout.Grouped);
    var hidden = demo.Render("ja-JP", "ja-JP", hideShipping: true);
    Require(flat.Rows[0] is { Path: "配送・送料", After: "1.500,50", Status: "変更" } &&
        flat.Markdown.Contains("明細・7・小計") && flat.Html.Contains("1.500,50") &&
        tree.Rows[0].After == "1,500.50" && tree.Markdown.Contains("&#160;単価") && tree.Html.Contains("単価") &&
        grouped.Markdown.Contains("### Delivery") && grouped.Html.Contains("<h3>Lines</h3>") &&
        grouped.Rows[0].After == "1.500,50", "Language, number format and layout are independent.");
    Require(hidden is { ChangeCount: 2, HiddenChangeCount: 1, EvaluationCount: 1, Rows.Count: 2 } &&
        !hidden.Html.Contains("送料") && !hidden.Markdown.Contains("送料") && demo.Render().EvaluationCount == 1,
        "Hiding a fee or switching output should reuse the original comparison.");
}

static void CheckStructure()
{
    // The ID stays fixed when the line moves. The relative order changes once.
    // 明細の移動で ID は変わらず、並べ替えを一つの変更として扱う。
    var demo = new Workshop();
    var first = demo.Before.Lines[0];
    var second = demo.Before.Lines[1];
    demo.After = demo.Before with { Lines = [second, first] };
    Require(demo.Render() is { ChangeCount: 0, Rows.Count: 3 }, "ByKey should ignore unrelated moves.");
    foreach (var scope in new[] { Scope.All, Scope.EntireOrder })
    {
        demo.Picker = new(scope, Quantity: true);
        demo.After = demo.Before with { Lines = [second, new(9, 35m, 3), first] };
        var added = demo.Render();
        Require(added.ChangeCount == 2 &&
            added.Rows.Single(row => row.Kind == "Reordered") is { Before: "7 → 8", After: "8 → 7" } &&
            added.Rows.Single(row => row is { LineId: 9, Name: "Subtotal" }) is
                { Before: null, After: "105", Kind: "Added", Status: "Added" } &&
            added.Rows.Where(row => row.LineId is 7 or 8).All(row => row.Kind == "Unchanged") &&
            added.Rows.Any(row => row.Name == "Line ID") == (scope == Scope.EntireOrder),
            "One addition and one reorder should leave both existing lines untouched.");

        demo.After = demo.Before with { Lines = [second] };
        var removed = demo.Render("ja");
        Require(removed.ChangeCount == 1 && removed.Rows.Single(row => row.Name == "数量" && row.LineId == 7)
            is { Before: "1", After: null, Kind: "Removed", Status: "削除" },
            "Removing one line is one change, even if several fields are visible.");
    }
    demo.Picker = new(Key: 7, Shipping: false);
    Require(demo.Render().Rows.All(row => row.Kind == "Removed"), "A missing counterpart is a removal.");
    demo.Before = demo.After;
    Require(demo.Render() is { ChangeCount: 0, Rows: [{ LineId: 7, Kind: "Missing" }] },
        "Missing on both sides is not a removal.");
}

static void CheckSelection()
{
    var demo = new Workshop();
    foreach (var scope in new[] { Scope.ByKey, Scope.All })
    for (int mask = 1; mask < 16; mask++)
    {
        var picker = new Picker(scope, scope == Scope.ByKey ? 8 : 7, (mask & 1) != 0, (mask & 2) != 0,
            (mask & 4) != 0, (mask & 8) != 0);
        demo.Picker = picker;
        var saved = demo.Save();
        var report = demo.Render();
        demo.Picker = new(Scope.EntireOrder);
        demo.Restore(saved);
        Require(demo.Save() == saved && demo.Render().Rows.SequenceEqual(report.Rows) &&
            (!picker.HasLines || demo.Picker == picker), $"Restore {scope}, field mask {mask}");
    }

    var lines = Order.StructureFields.Lines;
    var mixed = Order.StructureSchema.Select(lines.ByKey(7).UnitPrice, lines.ByKey(8).Quantity);
    var previous = demo.Picker;
    Reject<ArgumentException>(() => demo.Restore(mixed.SaveSelection()));
    Reject<ArgumentException>(() => demo.Restore(demo.Save().Replace("orders", "retired")));
    Reject<ArgumentException>(() => demo.Restore("{"));
    Require(demo.Picker == previous, "A failed restore must keep the previous selection.");

    demo.Picker = new(Shipping: false, UnitPrice: false, Subtotal: false);
    Require(!demo.Picker.IsValid && !demo.Picker.CanSave, "No selected fields.");
    Reject<InvalidOperationException>(() => demo.Render());
    demo.Picker = new(Scope.EntireOrder);
    Require(!demo.Picker.CanSave && demo.Render().ChangeCount == 5, "Entire order includes quantity and line 8.");
    Reject<InvalidOperationException>(() => demo.Save());
}

static void CheckFilter()
{
    // The comparison sees the other side even when that price is below the cutoff.
    // 片側の単価が条件を下回っても、比較では同じ明細を追える。
    var demo = new Workshop { Picker = new(Scope.Filtered, Shipping: false, Subtotal: false) };
    Require(!demo.Picker.CanSave && demo.Render() is
        { ChangeCount: 1, Rows: [{ LineId: 7, Before: "100", After: "50", Kind: "Modified" }] },
        "The price fell below the cutoff.");
    Reject<InvalidOperationException>(() => demo.Save());
    (demo.Before, demo.After) = (demo.After, demo.Before);
    demo.Picker = demo.Picker with { Minimum = 99.5m };
    var reversed = demo.Render();
    Require(reversed.Rows is [{ Before: "50", After: "100", Kind: "Modified" }] &&
        reversed.Code.Contains("price >= 99.5m"), "An after-only match must keep its previous price.");
}

static void CheckEvaluation()
{
    var line = new Line(7, 50m, 2);
    Require(LookupExample.Read(line, false) == new LookupExample(0, 2, null, null, null) &&
        LookupExample.Read(line, true) == new LookupExample(1, 2, 50, 100, 10) &&
        LookupExample.Read(line with { UnitPrice = 75 }, true) == new LookupExample(1, 2, 75, 150, 15),
        "Only the amounts need a price. A new read should use the revised price.");
    // Reading the unselected subtotal would overflow.
    // 対象外の小計を読み込んだ場合だけオーバーフローする入力を使う。
    var demo = new Workshop { Picker = new(UnitPrice: false, Subtotal: false) };
    demo.After = demo.After with { Lines = [new(7, decimal.MaxValue, 2)] };
    demo.Restore(demo.Save());
    Require(demo.EvaluationCount == 0 && demo.Render().Rows is [{ Name: "Shipping fee" }],
        "A saved fee selection should not read the subtotal.");
    demo.Picker = demo.Picker with { Subtotal = true };
    Reject<OverflowException>(() => demo.Render());
    demo.Reset();
    Require(demo.Render() is { EvaluationCount: 1, ChangeCount: 2 }, "Reset should discard the previous evaluation.");
}

static void Require(bool passed, string message)
{
    if (!passed) throw new InvalidOperationException(message);
}

static void Reject<T>(Action action) where T : Exception
{
    try { action(); }
    catch (T) { return; }
    throw new InvalidOperationException($"Expected {typeof(T).Name}.");
}

static void CheckEditor()
{
    var editor = new Workshop();
    var ids = new LineIds(editor);
    Require(ids.Take(false) == 9 && ids.Take(false) == 10 && ids.Take(true) == 9 &&
        ids.Take(true) == 10 && ids.Take(false) == 11, "Use separate IDs for the two orders.");
    var presets = new Presets();
    var first = presets.Add("  #7  ", editor.Picker);
    var second = presets.Add("All", new Picker(Scope.All, Quantity: true));
    var third = presets.Add("Price", new Picker(Scope.Filtered, Minimum: 10.5m));
    var full = presets.Add("Full order", new Picker(Scope.EntireOrder));
    Require(first.Selection == editor.Save() && second.Selection != first.Selection &&
        third.Selection is null && full.Selection is null, "Distinguish the selection payload and local controls.");
    var roundTrip = Presets.Decode(presets.Encode());
    Require(roundTrip.Items.SequenceEqual(presets.Items) && first.Name == "#7", "Remember every tab preset.");
    var order = editor.After;
    foreach (var p in roundTrip.Items.Reverse())
    {
        p.Apply(editor);
        Require(editor.Picker == p.Settings && ReferenceEquals(editor.After, order), "Restore only this selection.");
    }
    roundTrip.Remove(roundTrip.Items[1]);
    Require(roundTrip.Items.Count == 3 && roundTrip.Items[1] == third, "Only remove the selected entry.");
    var reload = Presets.Decode(roundTrip.Encode());
    Require(reload.Items.SequenceEqual(roundTrip.Items) && reload.Add("", editor.Picker).Id == 5,
        "Reloading must not renumber the remaining presets.");
    Require(Presets.Decode("invalid").Items.Count == 0 && Presets.Decode("[null]").Items.Count == 0,
        "Damaged tab storage must not prevent startup.");
}
