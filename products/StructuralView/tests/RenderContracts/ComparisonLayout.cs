using System.Globalization;
using System.Runtime.CompilerServices;
using Immutive.StructuralView;

internal static class ComparisonLayout
{
    private sealed record Amount(int Price);
    private sealed record Line(int Id, int Quantity, Amount Amount);
    private sealed record Quote(Line[] Lines);

    private static readonly StructureStyle English = new()
    {
        Culture = CultureInfo.InvariantCulture,
        UICulture = CultureInfo.GetCultureInfo("en-US")
    };

    internal static void Check()
    {
        var amount = StructureSchema.Define<Amount>("amount", b => b.Scalar("Price", x => x.Price));
        var line = StructureSchema.Define<Line>("line", b =>
        {
            b.Scalar("Quantity", x => x.Quantity);
            b.Group("Amount", x => x.Amount, amount);
        });
        var quote = StructureSchema.Define<Quote>("quote", b => b.Repeat("Lines", x => x.Lines, x => x.Id, line));
        var before = new Quote([new(7, 1001, new(9001)), new(8, 1002, new(9002))]);
        var after = new Quote([new(8, 1004, new(9002)), new(7, 1003, new(9001))]);
        var reordered = quote.Compare(before, after);
        CheckOrderAndValues(reordered);
        CheckLabels(reordered);
        CheckDisplayOutput(quote, before, after);

        var added = new Quote([.. before.Lines, new(9, 1010, new(9090))]);
        CheckDepth(quote.Compare(before, added), StructureChangeKind.Added);
        CheckDepth(quote.Compare(added, before), StructureChangeKind.Removed);
        Throws<ArgumentOutOfRangeException>(() => new StructureLayout.Flat { ChangedSubtreeDepth = -1 });
        Throws<ArgumentOutOfRangeException>(() => new StructureLayout.Tree { ComparisonOrder = (StructureComparisonOrder)7 });
        UseCase.Verified(36);
        UseCase.Verified(37);
    }

    internal static IEnumerable<StructureLayout> Layouts()
    {
        yield return new StructureLayout.Tree();
        foreach (var shape in Enum.GetValues<StructureTableShape>())
        {
            yield return new StructureLayout.Flat(shape);
            yield return new StructureLayout.Grouped(shape);
        }
    }

    private static void CheckDisplayOutput(StructureSchema<Quote> schema, Quote before, Quote after)
    {
        var tree = schema.Read(before);
        var diff = schema.Compare(before, after);
        var shown = tree.ForDisplay(English);
        var paired = diff.ForDisplay(English);
        foreach (var layout in Layouts())
        {
            var style = English with { Layout = layout };
            Require(shown.RenderMarkdown(layout) == tree.RenderMarkdown(style));
            Require(shown.RenderHtml(layout) == tree.RenderHtml(style));
            Require(shown.RenderJson(layout) == tree.RenderJson(style));
            Require(shown.RenderXml(layout) == tree.RenderXml(style));
            Require(paired.RenderMarkdown(layout) == diff.RenderMarkdown(style));
            Require(paired.RenderHtml(layout) == diff.RenderHtml(style));
            Require(paired.RenderJson(layout) == diff.RenderJson(style));
            Require(paired.RenderXml(layout) == diff.RenderXml(style));
        }
        bool ready = true;
        string Resolve(string text) => ready ? text : throw new Exception("表示済みの文言を再取得しました。");
        StructureStyle Format(string side) => (English with
        {
            Labels = new() { ResourceResolver = (key, _) => key == "RenderLabels.Item" ? Resolve(side) : null },
            PathSeparator = side + "/",
            SegmentPrefix = "[",
            SegmentSuffix = "]"
        }).WithMember<Line>("Amount", new() { Hidden = true })
          .WithMember<Line>("Quantity", new StructureItemStyle { Label = _ => Resolve("Qty") }
              .WithFormat<int>((v, _) => Resolve(side + "<" + v + ">")));
        var left = Format("old");
        var right = Format("new");
        var one = tree.ForDisplay(left);
        var two = diff.ForDisplay(left, right);
        var flat = new StructureLayout.Flat();
        var expected = tree.RenderMarkdown(left with { Layout = flat });
        var expectedJson = tree.RenderJson(left with { Layout = flat });
        var expectedXml = tree.RenderXml(left with { Layout = flat });
        ready = false;
        StructuredReports.CheckTables(two, flat);
        StructuredReports.CheckTables(two, flat with { ComparisonOrder = StructureComparisonOrder.Before });
        var html = two.RenderHtml();
        Require(html.Contains("old&lt;1001&gt;") && html.Contains("new&lt;1003&gt;"));
        Require(!html.Contains("9001") && !html.Contains("9002"));
        Require(html.Contains("old/[Qty]") && html.Contains("new/[Qty]"));
        Require(two.RenderMarkdown().Contains("| new |"));
        Require(two.RenderMarkdown(flat with { ComparisonOrder = StructureComparisonOrder.Before }).Contains("| old |"));
        Parallel.For(0, 12, _ =>
        {
            Require(one.RenderMarkdown(flat) == expected);
            Require(one.RenderJson(flat) == expectedJson && one.RenderXml(flat) == expectedXml);
            Require(two.RenderHtml() == html);
            using var writer = new StringWriter { NewLine = "\r\n" };
            two.WriteHtml(writer);
            writer.Write("end");
            Require(writer.ToString() == html.Replace("\n", "\r\n") + "end");
        });
        var hidden = English with { HiddenPaths = [StructurePath.Root] };
        Require(tree.ForDisplay(hidden).RenderHtml() == tree.RenderHtml(hidden));
        Require(diff.ForDisplay(hidden).RenderMarkdown() == diff.RenderMarkdown(hidden));
        Require(default(StructureDisplayTree).RenderMarkdown() == "");
        Throws<ArgumentNullException>(() => one.WriteMarkdown(null!));
        Throws<ArgumentNullException>(() => two.WriteHtml(null!));
    }

    private static void CheckOrderAndValues(StructureComparison comparison)
    {
        var original = comparison.Changes.ToArray();
        Require(original.Count(c => c.Kind == StructureChangeKind.Reordered) == 1);
        foreach (var layout in Layouts())
        {
            bool wide = layout is StructureLayout.Flat { Shape: StructureTableShape.Wide }
                or StructureLayout.Grouped { Shape: StructureTableShape.Wide };
            Require(layout.InlineValues == wide);
            var split = English with { Layout = layout with { InlineValues = false } };
            var inline = English with
            {
                Layout = layout with { InlineValues = true, ComparisonOrder = StructureComparisonOrder.Before },
                Labels = new() { InlineSeparator = "<to>" }
            };
            var text = comparison.RenderMarkdown(split);
            Require(text.Contains("1001 | 1003 | Modified"));
            Require(text.IndexOf("1002", StringComparison.Ordinal) < text.IndexOf("1001", StringComparison.Ordinal));
            if (wide) Require(text.Contains("Quantity (Before) | Quantity (After) | Quantity (Change)"));
            Require(comparison.RenderHtml(split).Contains("<td>1002</td><td>1004</td><td>Modified</td>"));
            text = comparison.RenderMarkdown(inline);
            Require(text.Contains("1001 &#60;to&#62; 1003") && text.Contains("1002 &#60;to&#62; 1004"));
            Require(text.IndexOf("1001", StringComparison.Ordinal) < text.IndexOf("1002", StringComparison.Ordinal));
            Require(comparison.RenderHtml(inline).Contains("1001 &lt;to&gt; 1003"));
            Require(comparison.Before.RenderMarkdown(inline) == comparison.Before.RenderMarkdown(split));
        }
        // 横持ちの空いた欄に直前の明細の値や判定を残さない。
        // An empty cell in a wide table must never carry over the preceding line's value or status.
        var splitWide = English with
        {
            Layout = new StructureLayout.Flat(StructureTableShape.Wide) { InlineValues = false },
            HiddenPaths = [original.Single(c => c.Before?.Value is 1001).Path],
            DifferencesOnly = false
        };
        var row = comparison.RenderMarkdown(splitWide).Split('\n').Single(s => s.StartsWith("| 7 |", StringComparison.Ordinal));
        Require(row.Contains("| *Hidden* | *Hidden* |  |") && !row.Contains("Modified"));
        Require(comparison.Changes.SequenceEqual(original));
    }

    private static void CheckDepth(StructureComparison comparison, StructureChangeKind kind)
    {
        var change = comparison.Changes.Single();
        Require(change.Kind == kind);
        int quantity = 0, price = 0;
        var style = English
            .WithMember<Line>("Quantity", new StructureItemStyle().WithFormat<int>((_, _) => { quantity++; return "units"; }))
            .WithMember<Amount>("Price", new StructureItemStyle().WithFormat<int>((_, _) => { price++; return "cost"; }));
        foreach (var layout in Layouts())
        {
            quantity = price = 0;
            var collapsed = comparison.RenderMarkdown(style with { Layout = layout });
            Require(collapsed.Contains("collapsed") && quantity == 0 && price == 0);
            var limited = style with { Layout = layout with { ChangedSubtreeDepth = 1 } };
            var partial = comparison.RenderHtml(limited);
            Require(partial.Contains("units") && !partial.Contains("cost") && quantity == 1 && price == 0);
            var all = comparison.RenderMarkdown(style with { Layout = layout with { ChangedSubtreeDepth = null } });
            Require(all.Contains("cost") && !all.Contains("collapsed") && quantity == 2 && price == 1);
            Require(comparison.Changes.Single() == change);
        }

        var secondary = English with
        {
            Layout = new StructureLayout.Tree
            {
                ComparisonOrder = kind == StructureChangeKind.Added ? StructureComparisonOrder.Before : StructureComparisonOrder.After
            },
            Labels = new() { OtherPathFormat = "{0} only / {1}" }
        };
        Require(comparison.RenderMarkdown(secondary).Contains("only / Lines / 9"));
    }

    private static void CheckLabels(StructureComparison comparison)
    {
        var seen = new HashSet<string>();
        var labels = new StructureLabels
        {
            Before = "Old",
            PathTransitionFormat = "{2} {3} from {0} {1}",
            ResourceResolver = (key, ui) =>
            {
                Require(seen.Add(key) && ui.Name == "en-US");
                return key == "RenderLabels.After" ? "New" : null;
            }
        };
        var style = English.WithMember<Quote>("Lines", new StructureItemStyle()
            .WithKeyFormat<int>((id, _) => $"A{id}", StructureSide.Before)
            .WithKeyFormat<int>((id, _) => $"B{id}", StructureSide.After)) with { Labels = labels };
        var text = comparison.RenderMarkdown(style);
        Require(text.Contains("New Lines / B7 / Quantity from Old Lines / A7 / Quantity"));
        Require(seen.Contains("RenderLabels.After") && !seen.Contains("RenderLabels.Before"));
        Require(text.Contains("Modified") && text.Contains("Old | New | Change"));
        foreach (var invalid in new StructureLabels[]
        {
            new() { CollapsedEventsFormat = "count" },
            new() { PartiallyVisibleChangesFormat = "{1}" },
            new() { UnrepresentedChangesFormat = "{0} {1}" },
            new() { PathTransitionFormat = "{0} {1} {2}" },
            new() { OtherPathFormat = "{1}" }
        })
            Throws<FormatException>(() => comparison.RenderHtml(English with { Labels = invalid }));
    }

    private static void Throws<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new InvalidOperationException($"Expected {typeof(T).Name}.");
    }

    private static void Require(bool ok, [CallerArgumentExpression(nameof(ok))] string? check = null)
    {
        if (!ok) throw new InvalidOperationException(check);
    }
}
