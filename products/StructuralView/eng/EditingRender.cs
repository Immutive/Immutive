using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using EditingDomain;
using Immutive.StructuralView;
using Immutive.StructuralView.Blazor;
using Immutive.StructuralView.Editing;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.HtmlRendering.Infrastructure;
using Microsoft.AspNetCore.Components.RenderTree;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using Editor = Immutive.StructuralView.Blazor.StructureEditor<EditingDomain.Shipment, EditingDomain.ShipmentStructureEditing.Fields0>;

using var services = new ServiceCollection().AddLogging().AddSingleton<IJSRuntime>(new NoJs()).BuildServiceProvider();
await CheckDiagnostics();
await CheckValueList();
await CheckGrid();
await CheckGridLayout();
await CheckGridSearch();
await CheckGridChoice();
await CheckMixedGridChoices();
await CheckSupplement();
await CheckBindingParity();
foreach (int count in args.Contains("--measure") ? new[] { 50, 10000 } : new[] { 50 })
{
    var original = new Shipment(new(1, 2), [.. Enumerable.Range(1, count).Select(i => new Parcel(i, 5, 1))], 0m, "Box");
    if (!args.Contains("--validation") || args.Contains("--views")) await CompareViews(original);
    if (args.Contains("--views")) continue;
    var optimized = await Render(original, false);
    var baseline = await Render(original, true);
    var page = await Render(original, false, count == 50 ? 5 : 50);
    var reference = await Render(original, true, count == 50 ? 5 : 50);
    if (!page.SequenceEqual(reference)) throw new Exception("Visible table differs from full evaluation.");
    if (!optimized.SequenceEqual(baseline)) throw new Exception("Hidden table changed the rendered form.");
}

async Task<List<string>> Render(Shipment original, bool full, int size = 0)
{
    var session = Shipment.StructureSchema.BeginEdit(original, validation: args.Contains("--validation"));
    await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
    // A custom policy must see every row. Use an unrestricted one as a reference implementation.
    // 常に許可する独自ポリシーで全行を評価し、非表示タブの省略時と表示を照合する。
    var parameters = ParameterView.FromDictionary(new Dictionary<string, object?>
    {
        ["Session"] = session, ["WarnOnLeave"] = false,
        ["Language"] = System.Globalization.CultureInfo.InvariantCulture,
        ["Layout"] = new EditorLayout<Shipment>
        {
            Tabs = size == 0, PageSize = size, Access = full ? _ => new(EditMode.Editable) : null
        }
    });
    var root = await renderer.Dispatcher.InvokeAsync(() => renderer.RenderComponentAsync<Editor>(parameters));
    List<string> output = [];
    void Capture()
    {
        var html = Regex.Replace(root.ToHtmlString(), "sv-[0-9a-f]{32}-", "sv-id-");
        if ((size == 0 ? html.Contains("sv-table") :
            Regex.Matches(html, "scope=\"row\"").Count != size) || !html.Contains("Parcels")) throw new Exception("Wrong tab.");
        output.Add(html);
    }
    var price = session.Fields.Parcels.ByKey(size == 0 ? 7 : original.Parcels.Length).Price;
    var fields = new List<EditField<decimal>> { session.Fields.Fee };
    if (size > 0) fields.Add(session.Fields.Parcels.ByKey(1).Price);
    fields.Add(price);
    foreach (var field in fields)
    {
        var times = new List<double>();
        var bytes = new List<long>();
        for (int i = 0; i < 9; i++)
        {
            await renderer.Dispatcher.InvokeAsync(() =>
            {
                long start = Stopwatch.GetTimestamp(), before = GC.GetAllocatedBytesForCurrentThread();
                field.Set(i % 2 + 6m);
                bytes.Add(GC.GetAllocatedBytesForCurrentThread() - before);
                times.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                Capture();
            });
        }
        Console.WriteLine($"rows={original.Parcels.Length} size={size} full={full} field={fields.IndexOf(field)} {field.Id} " +
            $"{times.Skip(2).Order().ElementAt(3):F3} ms {bytes.Skip(2).Order().ElementAt(3)} B");
    }
    await renderer.Dispatcher.InvokeAsync(() =>
    {
        price.SetInput("1e-", _ => (false, 0m));
        Capture();
        if (!output[^1].Contains("1 invalid field")) throw new Exception("Missing off-screen input error.");
        session.Revert();
        Capture();
        if (output[^1].Contains("1 invalid field")) throw new Exception("Stale error.");
    });
    return output;
}

async Task CompareViews(Shipment original)
{
    var queryRows = new List<string>();
    foreach (string mode in new[] { "table", "linked", "template", "query", "headers" })
    {
        var session = Shipment.StructureSchema.BeginEdit(original);
        var parcel = session.Fields.Parcels.ByKey(1);
        var price = parcel.Price;
        var headers = session.RowView(f => f.Parcels);
        if (mode == "headers")
        {
            if (!headers.Filter(price.Id, ">=5") || !headers.Filter(parcel.Quantity.Id, ">0"))
                throw new Exception("Header filter was not applied.");
            headers.Sort(price.Id, true);
            headers.GroupBy(parcel.Quantity.Id, true);
        }
        var layout = new EditorLayout<Shipment>
        {
            Tabs = false, PageSize = 50,
            RowViews = mode == "query" ? [session.RowView(f => f.Parcels, r => r.Price.Value,
                descending: true, filter: r => r.Price.Value >= 5 && r.Quantity.Value > 0,
                group: r => r.Quantity.Value == 1 ? "Single" : "Multiple")] : mode == "headers" ? [headers] : []
        };
        // Render only. Input conversion and focus are checked in the browser.
        // 描画を測定し、入力変換とフォーカスはブラウザーで確認する。
        if (mode == "template")
            layout.Field(Shipment.StructureFields.Parcels.All().Price, new(Template: input => builder =>
            {
                builder.OpenElement(0, "input");
                builder.AddAttribute(1, "class", "unit-price");
                builder.AddAttribute(2, "value", input.Text);
                builder.AddAttribute(3, "onchange", (ChangeEventArgs e) => { input.Input(e.Value?.ToString() ?? ""); });
                builder.CloseElement();
            }));
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        var parameters = ParameterView.FromDictionary(new Dictionary<string, object?>
        {
            ["Session"] = session, ["WarnOnLeave"] = false, ["Layout"] = layout,
            ["Language"] = System.Globalization.CultureInfo.InvariantCulture
        });
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var roots = new List<Microsoft.AspNetCore.Components.Web.HtmlRendering.HtmlRootComponent>();
            for (int view = 0; view < (mode == "linked" ? 2 : 1); view++)
                roots.Add(await renderer.RenderComponentAsync<Editor>(parameters));
            long[] bytes = new long[7];
            double[] times = new double[7];
            for (int i = -2; i < times.Length; i++)
            {
                int value = 11001 + (i & 1);
                long before = GC.GetAllocatedBytesForCurrentThread(), start = Stopwatch.GetTimestamp();
                price.Set(value);
                var elapsed = Stopwatch.GetElapsedTime(start);
                var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
                if (i >= 0) { times[i] = elapsed.TotalMilliseconds; bytes[i] = allocated; }
                foreach (var root in roots)
                {
                    var html = root.ToHtmlString();
                    if (Regex.Matches(html, "scope=\"row\"").Count != 50 ||
                        !html.Contains($"value=\"{value}\"") || !html.Contains("1 changed") ||
                        (mode == "template" && Regex.Matches(html, "unit-price").Count != 50) ||
                        (mode == "query" && (!html.Contains("Single") || !html.Contains("sv-sort"))))
                        throw new Exception($"Stale or incomplete {mode} view");
                    // Compare all visible row identities and rendered values outside the timed region.
                    if (mode is "query" or "headers")
                    {
                        var startRow = html.IndexOf("<th scope=\"row\"", StringComparison.Ordinal);
                        var rows = Regex.Replace(html[startRow..html.IndexOf("</tbody>", startRow, StringComparison.Ordinal)],
                            "sv-[0-9a-f]{32}-", "sv-id-");
                        if (mode == "query") queryRows.Add(rows);
                        else if (rows != queryRows[i + 2] || !html.Contains("sv-toggle-group") ||
                            !html.Contains($"({original.Parcels.Length})"))
                            throw new Exception("Header query changed the page or the group count.");
                    }
                }
            }
            Console.WriteLine($"rows={original.Parcels.Length} mode={mode} {times.Order().ElementAt(3):F3} ms {bytes.Order().ElementAt(3)} B");
        });
    }
}

async Task CheckGridSearch()
{
    // Flat rows exercise the shortcuts for storage order and sorted pages.
    var edit = Routes.StructureSchema.BeginEdit(new Routes([
        new(1, "Osaka", "Nara", 1), new(2, "Tokyo", "Kobe", 1), new(3, "Osaka", "Tokyo", 1),
        new(4, "Kyoto", "Kobe", 2), new(5, "Nara", "Osaka", 3)]));
    var query = edit.RowView(f => f.Trips);
    var row = edit.Fields.Trips.ByKey(1);
    var parameters = ParameterView.FromDictionary(new Dictionary<string, object?>
    {
        ["Session"] = edit, ["WarnOnLeave"] = false,
        ["Language"] = System.Globalization.CultureInfo.InvariantCulture,
        ["Layout"] = new EditorLayout<Routes> { Tabs = false, RowViews = [query], PageSize = 2 }
    });
    await using var renderer = new GridRenderer(services);
    await renderer.Dispatcher.InvokeAsync(async () =>
    {
        var root = renderer.BeginRenderingComponent(typeof(StructureEditor<Routes, RoutesStructureEditing.Fields0>), parameters);
        await root.QuiescenceTask;
        void ExpectKeys(params string[] keys)
        {
            var rows = Regex.Matches(root.ToHtmlString(), @"<th scope=""row"">(\d+)");
            if (!rows.Select(r => r.Groups[1].Value).SequenceEqual(keys))
                throw new Exception($"Expected search page: {string.Join(",", keys)}");
        }
        if (!query.Search("to", row.Origin.Id, row.Destination.Id) || query.SearchText != "to")
            throw new Exception("Search was not accepted.");
        ExpectKeys("2", "3");
        query.Sort(edit.FieldId(Routes.StructureFields.Trips.All().Id), descending: true);
        ExpectKeys("4", "3");
        await renderer.Click("sv-next");
        ExpectKeys("2");
        if (!query.Filter(row.Zone.Id, "=1")) throw new Exception("Zone filter rejected.");
        ExpectKeys("3", "2");
        await renderer.Click("sv-browse-values", row.Zone.Id);
        var menu = Regex.Match(root.ToHtmlString(), @"<select class=""sv-values"".*?</select>", RegexOptions.Singleline);
        var options = Regex.Matches(menu.Value, @"<option value=""\d+"">([^<]+)</option>");
        if (!options.Select(o => o.Groups[1].Value).SequenceEqual(["1 (2)", "2 (1)"]))
            throw new Exception("Zone counts must include all search matches before applying the zone filter.");
        if (!query.Search("") || query.SearchText != "") throw new Exception("Search did not clear.");
        await renderer.Click("sv-next");
        ExpectKeys("1");
    });
}

async Task CheckGridChoice()
{
    var edit = Routes.StructureSchema.BeginEdit(new Routes([
        .. Enumerable.Range(0, 11).Select(i => new Trip(40 + i, "Osaka", "Tokyo", 20 + i))]));
    var query = edit.RowView(f => f.Trips);
    string zone = edit.Fields.Trips.ByKey(40).Zone.Id;
    var parameters = ParameterView.FromDictionary(new Dictionary<string, object?>
    {
        ["Session"] = edit, ["WarnOnLeave"] = false, ["Culture"] = CultureInfo.InvariantCulture,
        ["Layout"] = new EditorLayout<Routes> { Tabs = false, RowViews = [query] }
    });
    await using var renderer = new GridRenderer(services);
    await renderer.Dispatcher.InvokeAsync(async () =>
    {
        var root = renderer.BeginRenderingComponent(typeof(StructureEditor<Routes, RoutesStructureEditing.Fields0>), parameters);
        await root.QuiescenceTask;
        var previous = CultureInfo.CurrentCulture;
        try
        {
            foreach (var (positive, negative) in new[] { ("+", "-"), ("1", "-"), ("+", "1") })
            {
                var culture = (CultureInfo)CultureInfo.InvariantCulture.Clone();
                culture.NumberFormat.PositiveSign = positive;
                culture.NumberFormat.NegativeSign = negative;
                CultureInfo.CurrentCulture = culture;
                await renderer.Click("sv-browse-values", zone);
                if (!root.ToHtmlString().Contains("<option value=\"10\">30 (1)</option>"))
                    throw new Exception("Missing zone 30 at option 10.");
                await renderer.Choose("");
                await renderer.Choose("99");
                if (query.FilterText(zone) != "") throw new Exception("Invalid option changed the filter.");
                await renderer.Choose("10");
                if (query.FilterText(zone) != "=30" || !query.Rows().Select(r => r.Key).SequenceEqual([50]) || edit.HasChanges)
                    throw new Exception($"Signs {positive}/{negative} mapped option 10 to {query.FilterText(zone)}.");
                query.Clear();
            }
        }
        finally { CultureInfo.CurrentCulture = previous; }
    });
    Console.WriteLine("Blazor grid choice mapped to the displayed row regardless of current culture signs.");
}

async Task CheckMixedGridChoices()
{
    var edit = Routes.StructureSchema.BeginEdit(new Routes([
        new(1, "Osaka", "Nara", 1, null), new(2, "Tokyo", "Kobe", 1, 10),
        new(3, "Osaka", "Tokyo", 1, double.NaN), new(4, "Kyoto", "Kobe", 1, 10),
        new(5, "Nara", "Osaka", 1, double.PositiveInfinity), new(6, "Kobe", "Tokyo", 1, 10)]));
    var query = edit.RowView(f => f.Trips);
    var distance = edit.Fields.Trips.ByKey(3).Distance;
    string restricted = distance.Problem("restricted").Target;
    bool allowCopy = true;
    const string skipped = "Some values cannot be used as filters and are omitted.";
    var parameters = ParameterView.FromDictionary(new Dictionary<string, object?>
    {
        ["Session"] = edit, ["WarnOnLeave"] = false,
        ["Language"] = CultureInfo.InvariantCulture, ["Culture"] = CultureInfo.InvariantCulture,
        ["Layout"] = new EditorLayout<Routes>
        {
            Tabs = false, RowViews = [query], ShowRow = (_, key) => key != "6",
            Access = m => new(EditMode.Editable, allowCopy || m.Address != restricted)
        }
    });
    await using var renderer = new GridRenderer(services);
    await renderer.Dispatcher.InvokeAsync(async () =>
    {
        var root = renderer.BeginRenderingComponent(typeof(StructureEditor<Routes, RoutesStructureEditing.Fields0>), parameters);
        await root.QuiescenceTask;
        await renderer.Click("sv-browse-values", distance.Id);
        var menu = Regex.Match(root.ToHtmlString(), @"<select class=""sv-values"".*?</select>", RegexOptions.Singleline);
        var choices = Regex.Matches(menu.Value, @"<option value=""\d+"">([^<]+)</option>");
        if (!root.ToHtmlString().Contains(skipped) ||
            !choices.Select(o => o.Groups[1].Value).SequenceEqual(["null (1)", "10 (2)"]))
            throw new Exception("Unselectable distances must not hide missing or finite choices: " + menu.Value);
        void ExpectRows(string filter, params string[] keys)
        {
            var rows = Regex.Matches(root.ToHtmlString(), @"<th scope=""row"">(\d+)");
            if (query.FilterText(distance.Id) != filter || edit.HasChanges ||
                !rows.Select(r => r.Groups[1].Value).SequenceEqual(keys))
                throw new Exception($"Expected filter '{filter}' and rows {string.Join(",", keys)} with no draft edits.");
        }
        await renderer.SearchChoices("NaN");
        ExpectRows("", "1", "2", "3", "4", "5");
        if (!root.ToHtmlString().Contains("No choices available.") || root.ToHtmlString().Contains(skipped))
            throw new Exception("An unselectable match alone must show the empty menu.");
        await renderer.SearchChoices("");
        await renderer.Choose("0");
        ExpectRows("null", "1");
        await renderer.Click("sv-browse-values", distance.Id);
        await renderer.SearchChoices("10");
        ExpectRows("null", "1");
        if (root.ToHtmlString().Contains(skipped) || !root.ToHtmlString().Contains("<option value=\"0\">10 (2)</option>"))
            throw new Exception("The finite choice must include both visible matches.");
        await renderer.Choose("0");
        ExpectRows("=10", "2", "4");
        await renderer.Click("sv-browse-values", distance.Id);
        await renderer.Click("sv-multiple", distance.Id);
        await renderer.Click("sv-select-shown", distance.Id);
        ExpectRows("=10", "2", "4");
        await renderer.Click("sv-apply-values", distance.Id);
        ExpectRows("", "1", "2", "4");
        await renderer.Click("sv-browse-values", distance.Id);
        allowCopy = false;
        edit.Refresh();
        ExpectRows("", "1", "2", "3", "4", "5");
        if (query.CanQuery(distance.Id) || query.FilterText(distance.Id) != "" || root.ToHtmlString().Contains(skipped) ||
            root.ToHtmlString().Contains("sv-check-value") ||
            root.ToHtmlString().Contains("class=\"sv-values\""))
            throw new Exception("Denying copy on even an unselectable distance must clear the column filter and choices.");
    });
}

async Task CheckGridLayout()
{
    var original = new Deliveries([new(7, 1, new("Tokyo", "HQ", 1), 9),
        new(8, 1, new("Osaka", "West", 2), 10), new(9, 2, new("Tokyo", "East", 3), 15)]);
    var first = Deliveries.StructureSchema.BeginEdit(original);
    var source = first.RowView(f => f.Orders);
    var order = first.Fields.Orders.ByKey(7);
    string price = order.Price.Id, quantity = order.Quantity.Id, city = order.ShipTo.City.Id;
    var current = Deliveries.StructureSchema.BeginEdit(original);
    var query = current.RowView(f => f.Orders, filter: row => row.Price.Value >= 10);
    var pending = current.Fields.Orders.ByKey(9);
    string restricted = pending.ShipTo.City.Problem("restricted").Target;
    bool allowCopy = true, hidePrice = false, visible = true, locked = false;
    ParameterView Parameters(DeliveriesEditSession session, EditRowView view, string culture) =>
        ParameterView.FromDictionary(new Dictionary<string, object?>
        {
            ["Session"] = session, ["WarnOnLeave"] = false,
            ["Culture"] = CultureInfo.GetCultureInfo(culture),
            ["Layout"] = new EditorLayout<Deliveries>
            {
                RowViews = [view], PageSize = 1, AllowColumnLayout = !locked,
                Access = m => new(hidePrice && m.Id == price ? EditMode.Hidden : EditMode.Editable,
                    allowCopy || m.Address != restricted),
                ShowRow = (_, _) => visible
            }
        });
    static void Check(bool ok, string issue)
    {
        if (!ok) throw new Exception("Grid layout: " + issue);
    }
    string json = "";
    await using var writer = new GridRenderer(services);
    await writer.Dispatcher.InvokeAsync(async () =>
    {
        var editor = new StructureEditor<Deliveries, DeliveriesStructureEditing.Fields0>();
        var root = writer.BeginRenderingComponent(editor, Parameters(first, source, "fr-FR"));
        await root.QuiescenceTask;
        await writer.Click("sv-right", price);
        await writer.Resize(price, 311);
        await writer.Click("sv-pin", price);
        await writer.Click("sv-hide", quantity);
        source.Sort(price, true);
        source.Sort(quantity, false, append: true);
        source.GroupBy(city, true);
        source.GroupBy(quantity, true);
        Check(source.Filter(price, ">=9,5") && source.Filter(city, "~o") &&
            source.FilterAny(quantity, ["1", "2"]), "valid saved inputs");
        source.ToggleGroup(9);
        Check(!source.Filter(price, "<"), "reject invalid replacement");
        order.ShipTo.Site.Set("private-draft");
        json = editor.SaveGridLayout(source) ?? throw new Exception("Missing displayed grid.");
        Check(!json.Contains("private-draft") && !json.Contains("Tokyo") && !json.Contains("West") &&
            !json.Contains("Osaka"), "do not persist draft, row data or collapsed paths");
    });

    await using var reader = new GridRenderer(services);
    await reader.Dispatcher.InvokeAsync(async () =>
    {
        var editor = new StructureEditor<Deliveries, DeliveriesStructureEditing.Fields0>();
        var root = reader.BeginRenderingComponent(editor, Parameters(current, query, "en-US"));
        await root.QuiescenceTask;
        current.EnableHistory(10);
        pending.Price.Set(17);
        pending.Quantity.SetInput("-", _ => (false, 0));
        Check(query.Search("East", pending.ShipTo.Site.Id), "host search");
        int queries = 0, edits = 0;
        query.Changed += (_, _) => queries++;
        current.Changed += (_, _) => edits++;
        var rejected = editor.RestoreGridLayout(query, json);
        string html = root.ToHtmlString();
        Check(rejected.Count == 0 && queries == 1 && edits == 0 && query.SearchText == "East" &&
            query.SortPriority(price) == -1 && query.SortPriority(quantity) == 2 &&
            query.GroupPriority(city) == 1 && query.GroupPriority(quantity) == 2 &&
            query.FilterValues(quantity).SequenceEqual(["1", "2"]) && query.FilterText(price) == ">=9,5" &&
            query.Rows().Select(r => r.Key).SequenceEqual([9]) &&
            html.Contains("width:311px") && html.Contains("sv-pinned") && html.Contains("sv-show-column") &&
            !html.Contains("data-sv-column=\"" + quantity + "\""), "one refresh with visual and typed query state");
        Check(ReferenceEquals(current.Original, original) && current.Fields.Orders.Keys().SequenceEqual([7, 8, 9]) &&
            pending.Quantity.InvalidText == "-" && pending.Price.Value == 17 && current.CanUndo,
            "no change to draft, invalid input, original or row order");
        foreach (string malformed in new[]
        {
            "{", "null", "\ud800", json.Replace("\"version\":1", "\"version\":99"),
            json.Replace("\"columns\":[", "\"columns\":[null,"), json.Replace("\"bands\":[]", "\"bands\":null"),
            json.Replace("deliveries", "other-schema")
        })
            Check(editor.RestoreGridLayout(query, malformed) is [{ ColumnId: null }] && queries == 1 &&
                query.FilterText(price) == ">=9,5", "reject invalid documents before replacing settings");
        query.Search("");
        await reader.Click("sv-show-column");
        html = root.ToHtmlString();
        Check(html.IndexOf("data-sv-column=\"" + price, StringComparison.Ordinal) >
            html.IndexOf("data-sv-column=\"" + quantity, StringComparison.Ordinal) &&
            query.Rows().Select(r => r.Key).SequenceEqual([9, 8]), "restore hidden sibling order and input culture");

        // The denied cell is on a different page. Do not wait for it to render to reject the query.
        allowCopy = false;
        hidePrice = true;
        rejected = editor.RestoreGridLayout(query, json);
        Check(rejected.Any(r => r.ColumnId == price) && rejected.Any(r => r.ColumnId == city) &&
            query.FilterText(city) == "" && query.FilterText(price) == "" && query.SortPriority(quantity) == 1 &&
            query.GroupPriority(quantity) == 1 && !root.ToHtmlString().Contains("sv-pinned"),
            "ignore restricted or missing fields without losing permitted priorities");
        allowCopy = true;
        hidePrice = false;
        current.Refresh();
        Check(query.GroupPriority(city) == 0 && query.FilterText(city) == "" && query.FilterText(price) == "",
            "do not resurrect forbidden terms after a grant");
        rejected = editor.RestoreGridLayout(query, json.Replace(price, "retired"));
        Check(rejected.Any(r => r.ColumnId == "retired") && query.FilterText(city) == "~o" &&
            query.SortPriority(price) == 0, "unrelated settings survive an unknown ID");
        rejected = editor.RestoreGridLayout(query, json.Replace("System.Decimal", "System.String"));
        Check(rejected.Any(r => r.ColumnId == price) && query.FilterText(price) == "", "reject changed storage types");
        rejected = editor.RestoreGridLayout(query, json.Replace("311", "2048"));
        Check(rejected.Any(r => r.ColumnId == price && r.Setting == "width") &&
            query.FilterText(price) == ">=9,5" && !root.ToHtmlString().Contains("width:2048px"),
            "reject an invalid width independently of a valid filter");
        rejected = editor.RestoreGridLayout(query, json.Replace(price, quantity));
        Check(rejected.Any(r => r.ColumnId == quantity) && query.SortPriority(quantity) == 0 &&
            query.GroupPriority(city) == 1, "ambiguous IDs cannot take over another column");
        rejected = editor.RestoreGridLayout(query, json.Replace("[\"1\",\"2\"]", "[\"1\",\"x\"]"));
        Check(rejected.Contains((quantity, "filter")) && query.FilterValues(quantity).Count == 0 &&
            query.FilterText(quantity) == "" && query.SortPriority(quantity) == 2,
            "a bad member invalidates the whole multiple selection, preserving the sort");
        locked = true;
        await editor.SetParametersAsync(Parameters(current, query, "en-US"));
        rejected = editor.RestoreGridLayout(query, json);
        Check(rejected.Contains((price, "layout")) && query.FilterText(price) == ">=9,5" &&
            !root.ToHtmlString().Contains("sv-pinned"), "locking the layout leaves queries available");
        Check(query.FilterAny(city, [null, "", "null", "Tokyo"]), "accept literal and missing values");
        var saved = editor.SaveGridLayout(query)!;
        query.Clear();
        Check(editor.RestoreGridLayout(query, saved).Count == 0 &&
            query.FilterValues(city).ToHashSet().SetEquals([null, "", "null", "Tokyo"]),
            "distinguish missing values from empty text and literal null");
        visible = false;
        Check(editor.RestoreGridLayout(query, json).Count > 0 && editor.SaveGridLayout(query) == null &&
            query.FilterText(price) == "", "no authorized rows");
        visible = true;
        var empty = Deliveries.StructureSchema.BeginEdit(new Deliveries([]));
        var vacant = empty.RowView(f => f.Orders);
        await editor.SetParametersAsync(Parameters(empty, vacant, "en-US"));
        Check(editor.SaveGridLayout(vacant) == null && editor.RestoreGridLayout(vacant, json).Count > 0 &&
            editor.RestoreGridLayout(query, json).Count > 0, "empty or detached table");
    });
    await using var paged = new GridRenderer(services);
    await paged.Dispatcher.InvokeAsync(async () =>
    {
        var model = new Shipment(new(1, 2), [new(1, 4, 1), new(2, 5, 2)], 0, null);
        var session = Shipment.StructureSchema.BeginEdit(model);
        var view = session.RowView(f => f.Parcels);
        var total = session.FieldId(Shipment.StructureFields.Parcels.All().Total);
        var editor = new Editor();
        var root = paged.BeginRenderingComponent(editor, ParameterView.FromDictionary(new Dictionary<string, object?>
        {
            ["Session"] = session, ["WarnOnLeave"] = false,
            ["Layout"] = new EditorLayout<Shipment> { Tabs = false, RowViews = [view], PageSize = 1 }
        }));
        await root.QuiescenceTask;
        view.Sort(total, false);
        var saved = editor.SaveGridLayout(view)!;
        view.Clear();
        session.ObserveExternal(model with { Parcels = [model.Parcels[0], new(2, decimal.MaxValue, 2)] });
        Check(session.ReloadExternal(), "load replacement snapshot");
        Check(editor.RestoreGridLayout(view, saved).Contains((total, "sort")) && view.SortPriority(total) == 0,
            "report unavailable calculated values outside the first page");
    });
    Console.WriteLine("Blazor grid layout round-trip, culture, access and schema changes passed.");
}

async Task CheckGrid()
{
    var deliveries = new Deliveries([new(7, 1, new("Tokyo", "HQ", 1), 9),
        new(8, 1, new("Osaka", "West", 2), 10), new(9, 2, new("Tokyo", "East", 3), 15)]);
    var edit = Deliveries.StructureSchema.BeginEdit(deliveries);
    var query = edit.RowView(f => f.Orders);
    var first = edit.Fields.Orders.ByKey(7);
    string price = first.Price.Id, quantity = first.Quantity.Id, city = first.ShipTo.City.Id;
    var parameters = ParameterView.FromDictionary(new Dictionary<string, object?>
    {
        ["Session"] = edit, ["WarnOnLeave"] = false,
        ["Language"] = System.Globalization.CultureInfo.InvariantCulture,
        ["Layout"] = new EditorLayout<Deliveries>
        {
            RowViews = [query], PageSize = 2,
            Conversions = new EditConversions().Add(first.Price, "¢", value => value * 100m, cents => cents / 100m)
        }
    });
    await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
    await renderer.Dispatcher.InvokeAsync(async () =>
    {
        var root = await renderer.RenderComponentAsync<StructureEditor<Deliveries, DeliveriesStructureEditing.Fields0>>(parameters);
        string Html() => root.ToHtmlString();
        void ExpectKeys(params string[] keys)
        {
            var rows = Regex.Matches(Html(), @"<th scope=""row"">(\d+)");
            if (!rows.Select(r => r.Groups[1].Value).SequenceEqual(keys))
                throw new Exception($"Unexpected page after header action: {string.Join(",", keys)}");
        }
        ExpectKeys("7", "8");
        if (!Html().Contains("Filter in stored units") || !Html().Contains("value=\"900\""))
            throw new Exception("Converted prices must identify the stored units used by the filter.");
        if (!Html().Contains("scope=\"colgroup\" colspan=\"3\"") || !Html().Contains("sv-sort"))
            throw new Exception("Missing address band or sort buttons.");
        query.Sort(quantity, false);
        query.Sort(price, true, append: true);
        ExpectKeys("8", "7");
        if (!query.Filter(price, ">=10")) throw new Exception("Numeric filter rejected.");
        ExpectKeys("8", "9");
        if (query.Filter(price, ">=bad")) throw new Exception("Invalid filter accepted.");
        ExpectKeys("8", "9");
        query.GroupBy(city, true);
        query.GroupBy(quantity, true);
        if (Regex.Matches(Html(), "sv-toggle-group").Count != 4) throw new Exception("Missing nested group heading.");
        query.ToggleGroup(8, 0);
        ExpectKeys("9");
        if (query.Rows().Count != 2 || edit.HasChanges) throw new Exception("Collapsing changed the result or draft.");
        query.Clear();
        query.Filter(price, ">99");
        ExpectKeys();
        if (!Html().Contains("sv-clear-grid")) throw new Exception("Cannot leave an empty filter result.");
        query.Clear();
        query.Sort(price, true);
        first.Price.Set(22);
        ExpectKeys("7", "9");
        if (edit.Original.Orders[0].Price != 9 || first.Price.Value != 22 || edit.Fields.Orders.ByKey(9).Price.Value != 15)
            throw new Exception("Changed the original or an adjacent row.");
        edit.Revert();
        ExpectKeys("9", "8");
        var dispatch = Dispatch.StructureSchema.BeginEdit(new Dispatch([new(987654321, [new(7, "Pen", 5m, 1)])]));
        var id = dispatch.FieldId(Dispatch.StructureFields.Depots.All().Id);
        var hidden = true;
        var nested = await renderer.RenderComponentAsync<StructureEditor<Dispatch, DispatchStructureEditing.Fields0>>(
            ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                ["Session"] = dispatch, ["WarnOnLeave"] = false,
                ["Layout"] = new EditorLayout<Dispatch>
                {
                    Tabs = false, RowViews = [dispatch.RowView(f => f.Depots.ByKey(987654321).Products)],
                    Access = member => new(hidden && member.Id == id ? EditMode.Hidden : EditMode.Editable)
                }
            }));
        var product = dispatch.Fields.Depots.ByKey(987654321).Products.ByKey(7);
        product.Price.SetInput("-", _ => (false, 0m));
        var html = nested.ToHtmlString();
        if (html.Contains("987654321") || !html.Contains("Depots [#1] / Products [7] / Price"))
            throw new Exception("A private key escaped into a nested heading, attribute or diagnostic.");
        hidden = false;
        product.Price.Set(8m);
        if (!nested.ToHtmlString().Contains("Depots [987654321] / Products"))
            throw new Exception("The authorized key did not return after permissions changed.");
        var depots = Dispatch.StructureFields.Depots;
        var reduced = Dispatch.StructureSchema.Transform(depots, d => d.Without(depots.Id))
            .BeginEdit(dispatch.Original);
        var excluded = await renderer.RenderComponentAsync<StructureEditor<Dispatch, DispatchStructureEditing.Fields0>>(
            ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                ["Session"] = reduced, ["WarnOnLeave"] = false,
                ["Layout"] = new EditorLayout<Dispatch> { Tabs = false }
            }));
        if (excluded.ToHtmlString().Contains("987654321") ||
            !excluded.ToHtmlString().Contains("Depots [#1] / Products") ||
            reduced.Fields.Depots.ByKey(987654321).Products.ByKey(7).Price.Value != 5m)
            throw new Exception("An excluded key must remain usable for identity only.");
    });
    Console.WriteLine("Blazor grid header spans, multi-sort, typed filters, grouping and draft identity passed.");
}

async Task CheckBindingParity()
{
    var original = new Shipment(new(10, 20), [new(7, 5, 2), new(8, 6, 1)], 1, "Box");
    var manual = ManualShipment.Begin(original);
    var generated = Shipment.StructureSchema.BeginEdit(original);
    var expected = await Exercise(manual, f => f.Parcels.ByKey(7).Price, f => f.Window.End, f => f.Note);
    var actual = await Exercise(generated, f => f.Parcels.ByKey(7).Price, f => f.Window.End, f => f.Note);
    if (!actual.SequenceEqual(expected)) throw new Exception("Manual and generated Shipment editors differ.");
    Console.WriteLine($"Shipment bindings: {actual.Count} identical renders, validation, revert, commit OK");

    async Task<List<string>> Exercise<F>(EditSession<Shipment, F> session, Func<F, EditField<decimal>> price,
        Func<F, EditField<int>> end, Func<F, EditField<string?>> note) where F : IEditFields
    {
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        var parameters = ParameterView.FromDictionary(new Dictionary<string, object?>
        {
            ["Session"] = session, ["WarnOnLeave"] = false,
            ["Language"] = System.Globalization.CultureInfo.InvariantCulture,
            ["Layout"] = new EditorLayout<Shipment> { Tabs = false }
        });
        var root = await renderer.Dispatcher.InvokeAsync(() =>
            renderer.RenderComponentAsync<StructureEditor<Shipment, F>>(parameters));
        var captures = new List<string>();
        void Capture()
        {
            var html = Regex.Replace(root.ToHtmlString(), "sv-[0-9a-f]{32}-", "sv-id-");
            if (!html.Contains("Box") || Regex.Matches(html, "scope=\"row\"").Count != 2)
                throw new Exception("Incomplete Shipment form.");
            captures.Add(html);
        }
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            Capture();
            price(session.Fields).Set(12m);
            end(session.Fields).Set(5);
            Capture();
            if (session.Problems.Count == 0 || !captures[^1].Contains("sv-changed") ||
                await session.CommitAsync((_, _) => throw new Exception("Invalid window reached storage.")))
                throw new Exception("Missing changes or validation.");
            session.Revert();
            Capture();
            if (session.HasChanges || session.Problems.Count != 0) throw new Exception("Revert failed.");
            session.Batch(f => { price(f).Set(12m); end(f).Set(21); note(f).Set("Box 2"); });
            Capture();
            if (!await session.CommitAsync((value, _) => Task.FromResult<Shipment?>(value)) ||
                session.HasChanges || session.Original is not { Window.End: 21, Note: "Box 2" } ||
                session.Original.Parcels[0].Total != 24 || session.Original.Parcels[1] != original.Parcels[1])
                throw new Exception("Wrong baseline.");
            Capture();
        });
        return captures;
    }
}

async Task CheckSupplement()
{
    var edit = Shipment.StructureSchema.BeginEdit(new Shipment(new(10, 20), [], 1.5m, "Box"));
    edit.EnableHistory(8);
    var fee = edit.Fields.Fee;
    var access = new EditAccess(EditMode.Editable);
    int calls = 0;
    var style = new FieldStyle(null, null, 0, "Fee", "Tax extra", "0", null)
    {
        InputMode = "numeric",
        Supplement = value => value is decimal amount
            ? $"<fee>{++calls}:{amount.ToString(System.Globalization.CultureInfo.InvariantCulture)}</fee>" : null
    };
    var (tab, group, order, label, hint, placeholder, template) = style;
    if ((tab, group, order, label, hint, placeholder, template) != (null, null, 0, "Fee", "Tax extra", "0", null) ||
        (style with { Label = "Other" }) is not { InputMode: "numeric", Supplement: not null })
        throw new Exception("FieldStyle constructor, deconstruction or copying changed.");

    var layout = new EditorLayout<Shipment>
    {
        Access = m => m.Id == fee.Id ? access : new(EditMode.Editable),
        Conversions = new EditConversions().Add(fee, "¢", value => value * 100m, cents => cents / 100m)
    }.Field(Shipment.StructureFields.Fee, style)
     .Field(Shipment.StructureFields.Note, new(Template: _ => builder => builder.AddMarkupContent(0, "<textarea></textarea>"))
     {
         InputMode = "decimal", Supplement = _ => throw new Exception("Evaluated supplement for a custom input.")
     });

    var parameters = ParameterView.FromDictionary(new Dictionary<string, object?>
    {
        ["Session"] = edit, ["WarnOnLeave"] = false, ["Layout"] = layout,
        ["Culture"] = System.Globalization.CultureInfo.InvariantCulture
    });
    await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
    await renderer.Dispatcher.InvokeAsync(async () =>
    {
        var root = await renderer.RenderComponentAsync<Editor>(parameters);
        string Html() => root.ToHtmlString();
        string Input() => Regex.Match(Html(), "<input [^>]*placeholder=\"0\"[^>]*>").Value;
        void CheckSupplementText(string amount)
        {
            if (!Regex.IsMatch(Html(), $"&lt;fee&gt;[0-9]+:{Regex.Escape(amount)}&lt;/fee&gt;"))
                throw new Exception("Expected an encoded supplement for the converted storage value.");
        }

        CheckSupplementText("1.5");
        if (!Input().Contains("inputmode=\"numeric\"") || !Input().Contains("value=\"150.0\"") ||
            !Regex.IsMatch(Input(), "aria-describedby=\"[^ ]+-hint [^ ]+-supplement\"") ||
            !Html().Contains("<textarea></textarea>") || Html().Contains("inputmode=\"decimal\""))
            throw new Exception("Expected standard input, its descriptions and the independent template. Input: " + Input());

        edit.ValidateWith(f => [f.Fee.Problem("Fee policy error")]);
        CheckSupplementText("1.5");
        if (!Regex.IsMatch(Input(), "aria-describedby=\"[^ ]+-error [^ ]+-hint [^ ]+-supplement\""))
            throw new Exception("Expected error, static hint and dynamic supplement descriptions together.");
        int checkedCalls = calls;
        fee.SetInput("bad", _ => (false, 0m));
        if (Html().Contains("sv-supplement") || calls != checkedCalls ||
            !Regex.IsMatch(Input(), "aria-describedby=\"[^ ]+-error [^ ]+-hint\""))
            throw new Exception("Failed conversion must retain the error and static hint without running the supplement.");
        edit.Undo();
        CheckSupplementText("1.5");
        edit.Redo();
        if (Html().Contains("sv-supplement")) throw new Exception("Redo displayed stale supplement text.");
        fee.Set(2m);
        CheckSupplementText("2");

        checkedCalls = calls;
        EditAccess[] restricted = [new(EditMode.Editable, false), new(EditMode.ReadOnly), new(EditMode.Disabled), default];
        foreach (var mode in restricted)
        {
            access = mode;
            edit.Refresh();
            var html = Html();
            if (calls != checkedCalls || html.Contains("sv-supplement") || html.Contains("Tax extra") != mode.Visible ||
                html.Contains("readonly") != (mode.Mode is EditMode.ReadOnly or EditMode.Disabled) ||
                (mode.Mode == EditMode.Disabled && !Regex.IsMatch(html, "<input [^>]*readonly[^>]*disabled")))
                throw new Exception($"Supplement leaked or the standard control changed with access {mode}.");
        }
        access = new(EditMode.Editable);
        edit.Refresh();
        CheckSupplementText("2");
    });
    Console.WriteLine("Blazor standard input descriptions, converted values, permissions and FieldStyle shape passed.");
}

async Task CheckDiagnostics()
{
    var edit = Bill.StructureSchema.BeginEdit(new Bill(1, 1));
    edit.Fields.Price.Set(11);
    if (await edit.CommitAsync((_, _) => throw new Exception("Invalid bill reached storage.")))
        throw new Exception("Accepted an invalid computed value.");
    var fr = System.Globalization.CultureInfo.GetCultureInfo("fr-FR");
    async Task<string> RenderBill(EditMode mode = EditMode.Editable)
    {
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        var parameters = ParameterView.FromDictionary(new Dictionary<string, object?>
        {
            ["Session"] = edit, ["WarnOnLeave"] = false,
            ["ProblemText"] = (Func<EditProblem, string>)(p => mode == EditMode.Hidden
                ? throw new Exception("Resolved a hidden diagnostic.") : p.Message),
            ["Language"] = fr, ["Culture"] = System.Globalization.CultureInfo.InvariantCulture,
            ["Labels"] = new StructureLabels
            {
                ResourceResolver = (key, culture) => (key, culture.Name) switch
                {
                    ("EditorLabels.Save", "fr-FR") => "Enregistrer",
                    ("EditorLabels.CountOne", "fr-FR") => "{0} modification, {1} erreur",
                    ("EditorLabels.Restricted", "fr-FR") => "Non visible",
                    _ => null
                }
            },
            ["Layout"] = new EditorLayout<Bill>
            {
                Access = m => new(m.Id == Bill.StructureFields.Total.Id ? mode : EditMode.Editable)
            }
        });
        var root = await renderer.Dispatcher.InvokeAsync(() =>
            renderer.RenderComponentAsync<StructureEditor<Bill, BillStructureEditing.Fields0>>(parameters));
        return await renderer.Dispatcher.InvokeAsync(() => root.ToHtmlString());
    }
    var visible = await RenderBill();
    if (!visible.Contains("TotalExceedsLimit") || !visible.Contains("1 modification, 1 erreur") ||
        !visible.Contains("Enregistrer") || !visible.Contains("General") ||
        !visible.Contains("aria-invalid=\"true\" tabindex=\"-1\""))
        throw new Exception("Computed error, French labels or fallback missing.");
    var disabled = await RenderBill(EditMode.Disabled);
    if (!disabled.Contains("TotalExceedsLimit") || disabled.Contains("class=\"sv-error\""))
        throw new Exception("Disabled field should explain the problem without offering focus.");
    var hidden = await RenderBill(EditMode.Hidden);
    if (hidden.Contains("TotalExceedsLimit") || !hidden.Contains("Non visible"))
        throw new Exception("Restricted diagnostic not redacted.");
    edit.Fields.Price.Set(2);
    edit.ValidateWith(f => [f.Price.Problem("Review price", warning: true),
        f.Price.Problem("Price error one"), f.Price.Problem("Price error two")]);
    var multiple = await RenderBill();
    if (!multiple.Contains("Review price") || !multiple.Contains("Price error one") ||
        !multiple.Contains("Price error two") || multiple.Contains("TotalExceedsLimit"))
        throw new Exception("Lost or stale diagnostics.");
    Console.WriteLine("Computed, restricted and simultaneous diagnostics, custom UI language and fallback passed.");
}

async Task CheckValueList()
{
    var edit = Scores.StructureSchema.BeginEdit(new Scores([5, 5]));
    await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
    var parameters = ParameterView.FromDictionary(new Dictionary<string, object?>
    {
        ["Session"] = edit, ["WarnOnLeave"] = false, ["Layout"] = new EditorLayout<Scores> { Tabs = false }
    });
    await renderer.Dispatcher.InvokeAsync(async () =>
    {
        var root = await renderer.RenderComponentAsync<StructureEditor<Scores, ScoresStructureEditing.Fields0>>(parameters);
        void Expect(params string[] expected)
        {
            var html = root.ToHtmlString();
            var table = html[html.IndexOf("<tbody>", StringComparison.Ordinal)..html.IndexOf("</tbody>", StringComparison.Ordinal)];
            var inputs = Regex.Matches(table, @"<input [^>]*value=""([^""]*)""");
            var labels = Regex.Matches(table, @"<th scope=""row"">(-?\d+)");
            if (!labels.Select(m => int.Parse(m.Groups[1].Value)).SequenceEqual(Enumerable.Range(0, expected.Length)) ||
                !inputs.Select(m => m.Groups[1].Value).SequenceEqual(expected))
                throw new Exception("Wrong scalar row order or value: " + table);
        }
        var rows = edit.Fields.Values;
        Expect("5", "5");
        var second = rows.ByIndex(1);
        second.Set(6);
        Expect("5", "6");
        rows.Move(1, 0);
        Expect("6", "5");
        rows.Add(7);
        Expect("6", "5", "7");
        rows.RemoveAt(1);
        Expect("6", "7");
        second.SetInput("-", _ => (false, 0));
        Expect("-", "7");
        if (!root.ToHtmlString().Contains("class=\"sv-error\""))
            throw new Exception("Missing conversion error after row move.");
        rows.RevertAll();
        Expect("5", "5");
    });

    // Collection validation can include any value, even one on another page.
    var invalid = Scores.StructureSchema.BeginEdit(new Scores([5, 5]));
    var secondScore = invalid.Fields.Values.ByIndex(1);
    secondScore.Set(-1);
    if (await invalid.CommitAsync((_, _) => throw new Exception("Invalid scores reached storage.")))
        throw new Exception("Accepted a negative score.");
    var problem = invalid.Problems.Single();
    var cell = secondScore.Problem("test").Target;
    async Task CheckMessage(EditorLayout<Scores> layout, string message, bool visible = false)
    {
        var view = ParameterView.FromDictionary(new Dictionary<string, object?>
        {
            ["Session"] = invalid, ["WarnOnLeave"] = false, ["Layout"] = layout,
            ["Language"] = System.Globalization.CultureInfo.InvariantCulture,
            ["ProblemText"] = (Func<EditProblem, string>)(p => visible
                ? p.Message : throw new Exception("Resolved a partial list diagnostic."))
        });
        await using var app = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        await app.Dispatcher.InvokeAsync(async () =>
        {
            var ui = await app.RenderComponentAsync<StructureEditor<Scores, ScoresStructureEditing.Fields0>>(view);
            var html = ui.ToHtmlString();
            if (Regex.Matches(html, Regex.Escape(message)).Count != (visible ? 1 : 0) ||
                html.Contains("A restricted or unavailable field needs attention.") == visible)
                throw new Exception("Scalar list diagnostic or fallback missing or repeated: " + html);
        });
    }
    const string message = "Scores must be non-negative.";
    await CheckMessage(new() { Tabs = false }, message, visible: true);
    await CheckMessage(new() { Tabs = false, PageSize = 1 }, message);
    await CheckMessage(new() { Tabs = false, ShowRow = (_, key) => key != "1" }, message);
    await CheckMessage(new() { Tabs = false, Access = m =>
        new(m.Address == problem.Target || m.Address == cell ? EditMode.Hidden : EditMode.Editable) }, message);
    await CheckMessage(new() { Tabs = false, Access = m => new(EditMode.Editable, m.Address != cell) }, message);
    secondScore.Set(10);
    invalid.ValidateWith(_ => [new EditProblem(problem.Target, "Check scores", Warning: true)]);
    await CheckMessage(new() { Tabs = false }, "Check scores", visible: true);
    await CheckMessage(new() { Tabs = false, PageSize = 1 }, "Check scores");
    Console.WriteLine("Blazor scalar list order, errors and restricted collection messages passed.");
}

[GenerateStructureSchema("routes"), GenerateStructureEdits]
public sealed record Routes(System.Collections.Immutable.ImmutableArray<Trip> Trips);
public sealed record Trip([property: StructureSchemaKey] int Id, string Origin, string Destination, int Zone,
    double? Distance = null);

// Dispatch the actual controls from this test's single root component.
#pragma warning disable BL0006
sealed class GridRenderer(IServiceProvider services)
    : StaticHtmlRenderer(services, services.GetRequiredService<ILoggerFactory>())
{
    public Task Click(string button, string? column = null) => Dispatch(button, column, "onclick", new MouseEventArgs());
    public Task Resize(string column, int pixels) =>
        Dispatch("sv-width", column, "onchange", new ChangeEventArgs { Value = pixels.ToString(CultureInfo.InvariantCulture) });
    public Task SearchChoices(string text) => Dispatch("sv-value-search", null, "oninput", new ChangeEventArgs { Value = text });
    public Task Choose(string value) => Dispatch("sv-values", null, "onchange", new ChangeEventArgs { Value = value });

    private Task Dispatch(string control, string? column, string attribute, EventArgs args)
    {
        var frames = GetCurrentRenderTreeFrames(0);
        string? current = null;
        bool match = false;
        for (int i = 0; i < frames.Count; i++)
        {
            var frame = frames.Array[i];
            if (frame.FrameType != RenderTreeFrameType.Attribute) { match = false; continue; }
            if (frame.AttributeName == "data-sv-column") current = frame.AttributeValue as string;
            if (frame.AttributeName == "class")
                match = Equals(frame.AttributeValue, control) && (column == null || current == column);
            if (match && frame.AttributeName == attribute)
                return DispatchEventAsync(frame.AttributeEventHandlerId, null, args);
        }
        throw new Exception($"Missing {control} for {column}.");
    }
}
#pragma warning restore BL0006

[GenerateStructureSchema("bill"), GenerateStructureEdits]
public sealed record Bill(int Quantity, int Price)
{
    [System.ComponentModel.DataAnnotations.Range(1, 10, ErrorMessage = "TotalExceedsLimit")]
    public int Total => Quantity * Price;
}

sealed class NoJs : IJSRuntime
{
    public ValueTask<T> InvokeAsync<T>(string id, object?[]? args) => throw new NotSupportedException();
    public ValueTask<T> InvokeAsync<T>(string id, CancellationToken token, object?[]? args) => throw new NotSupportedException();
}
