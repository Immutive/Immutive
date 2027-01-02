using System.Collections.Immutable;
using System.Diagnostics;
using System.Globalization;
using EditingDomain;
using Immutive.StructuralView;
using Immutive.StructuralView.Editing;

[GenerateStructureSchema("schedule"), GenerateStructureEdits]
internal sealed record Schedule(ImmutableArray<Booking> Bookings);

internal sealed record Booking([property: StructureSchemaKey] int Id, string? City, decimal Price,
    DateOnly Day, bool Paid, Service Service, int? Count)
{
    public decimal PerItem => Count == 0 ? throw new ArgumentOutOfRangeException(nameof(Count)) : Price / (Count ?? 1);
}

internal static class RowViewContracts
{
    private static void Check(bool ok, string requirement)
    {
        if (!ok) throw new Exception("Row view: " + requirement);
    }

    internal static async Task Run()
    {
        var day = new DateOnly(2026, 12, 21);
        var original = new Schedule([
            new(8, "West", 10.5m, day, true, Service.Economy, 1),
            new(2, "East", 2m, day.AddDays(1), false, Service.Priority, null),
            new(5, "West", 10.5m, day, false, Service.Economy, 3),
            new(3, "West", 10.5m, day, true, Service.Priority, 1),
            new(4, null, 2m, day.AddDays(2), true, Service.Priority, 1)]);
        var edit = Schedule.StructureSchema.BeginEdit(original);
        edit.EnableHistory(10);
        var table = edit.Fields.Bookings;
        var view = edit.RowView(f => f.Bookings);
        var columns = Schedule.StructureFields.Bookings.All();
        string price = edit.FieldId(columns.Price), count = edit.FieldId(columns.Count);
        string city = edit.FieldId(columns.City), paid = edit.FieldId(columns.Paid);
        int changes = 0;
        view.Changed += (_, _) => changes++;
        int[] Keys() => view.Rows().Select(r => r.Key).ToArray();
        var fr = CultureInfo.GetCultureInfo("fr-FR");
        var en = CultureInfo.GetCultureInfo("en-US");

        view.Sort(price, false);
        view.Sort(count, true, append: true);
        Check(Keys().SequenceEqual([4, 2, 5, 8, 3]) && view.SortPriority(price) == 1 &&
            view.SortPriority(count) == -2 && changes == 2, "numeric priority, stable ties, null last descending");
        view.Sort(count, false, append: true);
        Check(Keys().SequenceEqual([2, 4, 8, 3, 5]), "null first ascending");
        view.Sort(price, null);
        Check(view.SortPriority(count) == 1 && Keys().SequenceEqual([2, 8, 3, 4, 5]), "promote secondary key");
        view.Sort(price, true);
        Check(view.SortPriority(count) == 0 && Keys().SequenceEqual([8, 5, 3, 2, 4]), "single descending");
        view.Clear();
        Check(!edit.HasChanges && table.Keys().SequenceEqual([8, 2, 5, 3, 4]), "header state never moves storage");

        view.Project(table, culture: fr);
        Check(view.Filter(price, ">=10,5") && view.Filter(paid, "true") &&
            view.Filter(city, "~ES") && Keys().SequenceEqual([8, 3]), "French decimal, boolean and substring");
        var accepted = changes;
        Check(!view.Filter(price, ">=10.5") && !view.Filter(price, "<") && !view.Filter(count, "~3") &&
            view.FilterText(price) == ">=10,5" && accepted == changes, "invalid input preserves accepted query");
        Check(view.Project(table, culture: en)!.Select(r => r.Key).SequenceEqual([8, 3]),
            "do not reinterpret an accepted operand on a culture change");
        Check(view.Filter(edit.FieldId(columns.Service), "Priority") && Keys().SequenceEqual([3]), "enum");
        view.Clear();
        Check(view.Filter(edit.FieldId(columns.Day), ">2026-12-21") && view.Filter(count, "null") &&
            Keys().SequenceEqual([2]), "date boundary and null");
        Check(view.Filter(count, "!null") && Keys().SequenceEqual([4]) && view.Filter(count, null) &&
            view.Filter(city, "null") && Keys().SequenceEqual([4]), "unset numeric and text");
        Check(view.Filter(city, "") && view.Filter(price, ">100") && view.Project(table)!.Count == 0 &&
            view.CanQuery(price) && view.Filter(price, "<=2") && Keys().SequenceEqual([2, 4]),
            "empty query retains the column needed to recover");
        view.Clear();
        Check(view.Search("null", city) && Keys().Length == 0, "search treats null as text, not a missing value");
        view.Clear();

        Check(view.FilterAny(city, ["", "null"]) && Keys().Length == 0 &&
            view.FilterAny(city, ["", "null", null]) && view.FilterValues(city).Count == 3 &&
            Keys().SequenceEqual([4]), "distinguish empty, literal null and missing");
        string?[] chosen = ["East", null, "East"];
        Check(view.FilterAny(city, chosen), "select missing and non-missing values together");
        chosen[0] = "West";
        Check(Keys().SequenceEqual([2, 4]) && view.FilterValues(city).Count == 2 &&
            view.FilterText(city) == "" && view.Filter(paid, "true") && Keys().SequenceEqual([4]),
            "snapshot choices, match any in the column and intersect with other columns");
        view.Project(table, access: m => new(EditMode.Editable, m.Id != city));
        Check(view.FilterValues(city).Count == 0 && !view.FilterAny(city, ["East", "West"]) &&
            Keys().SequenceEqual([8, 3, 4]), "copy denial removes the whole set and rejects replacement");
        view.Clear();
        view.Project(table, culture: fr);
        Check(view.FilterAny(price, ["10,5", "10,50", "9"]) && view.FilterValues(price).Count == 2 &&
            Keys().SequenceEqual([8, 5, 3]), "deduplicate typed values, not their display text");
        accepted = changes;
        Check(!view.FilterAny(price, ["2", "invalid"]) && changes == accepted &&
            view.Project(table, culture: en)!.Select(r => r.Key).SequenceEqual([8, 5, 3]),
            "a bad replacement or culture change cannot reinterpret an accepted set");
        var limit = Enumerable.Range(1, 100).Select(x => x.ToString(en)).ToArray();
        Check(view.FilterAny(price, limit) && !view.FilterAny(price, [.. limit, "10.5"]) &&
            view.FilterValues(price).Count == 100 && Keys().SequenceEqual([2, 4]),
            "accept 100 and reject 101 without partial application");
        Check(view.FilterAny(price, ["2"]) && view.FilterValues(price).Count == 0 && view.FilterText(price) == "=2" &&
            view.FilterAny(price, []) && Keys().Length == 5 && !edit.HasChanges && !edit.CanUndo,
            "one choice is an equality filter, empty clears, header changes stay out of draft history");

        view.GroupBy(city, true);
        view.GroupBy(paid, true);
        var grouped = view.Project(table)!;
        Check(grouped.Select(r => r.Key).SequenceEqual([8, 3, 5, 2, 4]) && view.GroupPriority(paid) == 2 &&
            grouped[0].Group == "West (3) / True (2)" && grouped[2].Group == "West (3) / False (1)",
            "counts over all matches and stable hierarchical order");
        view.ToggleGroup(3);
        Check(view.Project(table)!.Select(r => r.Key).SequenceEqual([8, 5, 2, 4]) &&
            view.Rows().Sum(r => r.Fields.Price.Value) == 35.5m, "collapse includes all matches in totals");
        view.ToggleGroup(8, 0);
        Check(view.Project(table)!.Select(r => r.Key).SequenceEqual([8, 2, 4]), "collapse parent");
        view.ToggleGroup(8);
        Check(view.Project(table)!.Select(r => r.Key).SequenceEqual([8, 5, 2, 4]), "expand preserves children");
        table.ByKey(3).City.Set("East");
        Check(view.Project(table)!.Select(r => r.Key).SequenceEqual([8, 5, 2, 3, 4]) && edit.Undo() &&
            view.Project(table)!.Count == 4 && edit.Redo() && edit.Undo(), "membership and independent collapse by parent");

        view.Sort(city, false);
        Check(view.Filter(city, "West"), "filter before access change");
        var denyAddress = table.ByKey(5).City.Problem("unavailable").Target;
        var permitted = view.Project(table, m => new(EditMode.ReadOnly, m.Address != denyAddress), key => key != 4)!;
        Check(!view.CanQuery(city) && view.SortPriority(city) == 0 && view.GroupPriority(city) == 0 &&
            view.FilterText(city) == "" && !view.Filter(city, "East") &&
            permitted.Select(r => r.Key).SequenceEqual([8, 3, 2, 5]) && permitted[0].Group == "True (2)",
            "one copy restriction disables the column before projecting order or counts");
        view.Clear();
        Check(view.Project(table, _ => new(EditMode.Hidden))!.All(r => r.Group == null) &&
            !view.CanQuery(price) && !view.Filter(price, ">=2"), "deny hidden predicates");
        view.Project(table);
        Check(view.CanQuery(price) && Keys().SequenceEqual([8, 2, 5, 3, 4]), "restored access never restores denied terms");
        view.GroupBy(city, true);
        view.Sort(count, true);
        Check(view.Filter(city, "West") && view.Project(table, include: _ => false)!.Count == 0 &&
            view.FilterText(city) == "" && view.SortPriority(count) == 0 && view.GroupPriority(city) == 0 &&
            view.Project(table)!.Select(row => row.Key).SequenceEqual([8, 2, 5, 3, 4]),
            "revoking access to every row removes the previous viewer's query");

        string computed = edit.FieldId(columns.PerItem);
        Check(view.Filter(computed, "null") && Keys().Length == 0, "calculated values available");
        table.ByKey(5).Count.Set(0);
        Check(Keys().SequenceEqual([8, 2, 5, 3, 4]) && !view.CanQuery(computed) &&
            view.FilterText(computed) == "", "failed computation cannot match a null filter");
        Check(edit.Undo() && view.Project(table)!.Count == 5 && view.CanQuery(computed), "calculation available again");

        var restricted = edit.RowView(f => f.Bookings, filter: row => row.City.Value != null,
            group: row => row.Paid.Value ? "Paid" : "Pending");
        restricted.Sort(price, false);
        Check(restricted.Rows().Select(r => r.Key).SequenceEqual([2, 5, 8, 3]), "preserve host groups after sorting");
        restricted.GroupBy(city, true);
        Check(restricted.Project(table)![1].Group == "Pending / West (1)", "nested inside host group");
        restricted.ToggleGroup(5);
        restricted.Clear();
        Check(restricted.Rows().Select(r => r.Key).SequenceEqual([8, 3, 2, 5]),
            "clearing headers retains host filter and group");

        // Distinct screens share the draft. Their projection state and access rules are local.
        var reviewer = edit.RowView(f => f.Bookings);
        bool mayReadCity = true;
        IReadOnlyList<(int Key, string? Group)> shown = [];
        void RefreshReview(object? sender, EventArgs args) => shown = reviewer.Project(table,
            m => new(!mayReadCity && m.Id == city ? EditMode.Hidden : EditMode.ReadOnly))!;
        reviewer.Changed += RefreshReview;
        edit.Changed += RefreshReview;
        reviewer.GroupBy(city, true);
        reviewer.ToggleGroup(8);
        view.GroupBy(city, true);
        Check(shown.Count == 3 && view.Project(table)!.Count == 5, "collapse is local to a view");
        mayReadCity = false;
        edit.Refresh();
        Check(shown.Count == 5 && shown.All(row => row.Group == null) && !reviewer.CanQuery(city) &&
            view.Project(table)![0].Group == "West (3)", "revocation removes stale headings on just one screen");
        mayReadCity = true;
        edit.Refresh();
        Check(reviewer.CanQuery(city) && shown.All(row => row.Group == null), "restoring access keeps grouping cleared");
        reviewer.Changed -= RefreshReview;
        edit.Changed -= RefreshReview;
        view.Clear();

        view.Sort(price, false);
        Check(view.Filter(price, "<3"), "two low-price rows");
        var frozen = new EditRange(view.Rows().Select(row => new[] { row.Fields.Price.Bind(
            () => new(EditMode.Editable), p => p.ToString(en),
            t => (decimal.TryParse(t, NumberStyles.Number, en, out var p), p)) }));
        Check(edit.Paste(frozen, "11\n12") == PasteResult.Applied && Keys().Length == 0 &&
            table.ByKey(2).Price.Value == 11 && table.ByKey(4).Price.Value == 12 && edit.Undo() &&
            Keys().SequenceEqual([2, 4]) && edit.Redo(), "a paste retains both keys when the first row leaves the filter");
        Check(await edit.CommitAsync((model, _) => Task.FromResult<Schedule?>(model)) &&
            edit.Original.Bookings.Select(r => r.Id).SequenceEqual([8, 2, 5, 3, 4]) &&
            edit.Paste(frozen, "9\n8") == PasteResult.Stale && view.Project(edit.Fields.Bookings)!.Count == 0,
            "reproject with the new generation and reject the old range");
        Check(original.Bookings[1].Price == 2m, "snapshot stays immutable");

        // A new snapshot can keep both the row count and every sort value.
        // The final row still needs a fresh identity check before showing page one.
        var list = new Schedule([.. Enumerable.Range(1, 103).Select(i => original.Bookings[0] with { Id = i })]);
        var live = Schedule.StructureSchema.BeginEdit(list);
        var sorted = live.RowView(f => f.Bookings);
        sorted.Sort(price, true);
        int[] PageTwo() => sorted.Project(live.Fields.Bookings)!.Skip(50).Take(50).Select(r => r.Key).ToArray();
        Check(PageTwo().SequenceEqual(Enumerable.Range(51, 50)), "ties across two page boundaries");
        var replaced = list.Bookings.SetItem(50, list.Bookings[50] with { Id = 701 });
        live.ObserveExternal(new Schedule(replaced));
        Check(live.ReloadExternal() && PageTwo().SequenceEqual(Enumerable.Range(52, 49).Prepend(701)),
            "same count and sort values, new row key");
        live.ObserveExternal(new Schedule(replaced.SetItem(102, replaced[0])));
        Check(live.ReloadExternal(), "receive the replacement snapshot");
        bool rejected = false;
        try { PageTwo(); }
        catch (InvalidOperationException e) when (e.Message == "Duplicate row key") { rejected = true; }
        Check(rejected, "off-page duplicate must fail a sorted projection");

        var empty = Schedule.StructureSchema.BeginEdit(new Schedule([]));
        var added = empty.RowView(f => f.Bookings);
        Check(!added.CanQuery(price), "no header binding without a row");
        empty.Fields.Bookings.Add(original.Bookings[0]);
        Check(added.CanQuery(price), "discover columns after first addition");
        added.Sort(price, true);
        empty.Fields.Bookings.Remove(8);
        Check(added.Project(empty.Fields.Bookings, include: _ => true)!.Count == 0 &&
            added.SortPriority(price) == -1, "a genuinely empty table preserves header state");

        var deliveries = Deliveries.StructureSchema.BeginEdit(new Deliveries([
            new(7, 1, new("West", "Market", 2), 9), new(8, 1, new("East", "Westside", 1), 5),
            new(9, 2, new("West", "WEST", 1), 3), new(10, 2, new("We", "st", 2), 6)]));
        var destination = Deliveries.StructureFields.Orders.All().ShipTo;
        var detail = deliveries.RowView(f => f.Orders);
        string nestedCity = deliveries.FieldId(destination.City);
        string groupId = deliveries.GroupColumn(destination.Source, _ => "").Id;
        string site = deliveries.FieldId(destination.Site), floor = deliveries.FieldId(destination.Floor);
        int[] Matches() => detail.Rows().Select(r => r.Key).ToArray();
        int notifications = 0;
        detail.Changed += (_, _) => notifications++;
        string[] scope = [nestedCity, site, site];
        Check(detail.Search("wEsT", scope), "accept an explicit set of string columns");
        Array.Fill(scope, floor);
        Check(Matches().SequenceEqual([7, 8, 9]) && !deliveries.HasChanges,
            "any column, one match per row, no cross-column substring or borrowed array");
        Check(!detail.Search("East") && !detail.Search("East", site, floor) &&
            !detail.Search("East", "missing") && notifications == 1 && detail.SearchText == "wEsT",
            "invalid search leaves the last accepted scope, text and notifications intact");
        Check(detail.Filter(floor, "=1") && Matches().SequenceEqual([8, 9]), "combine search with a column filter");
        deliveries.Fields.Orders.ByKey(8).ShipTo.Site.Set("Store");
        Check(Matches().SequenceEqual([9]) && detail.Search("") && detail.SearchText == "" &&
            Matches().SequenceEqual([8, 9]), "read live fields and clear just the search");
        Check(detail.Search("west", site) && Matches().SequenceEqual([9]), "only the requested column");
        detail.Clear();
        Check(detail.SearchText == "" && Matches().SequenceEqual([7, 8, 9, 10]), "clear all query terms");
        Check(detail.Search("West", nestedCity, site), "search before a change of parent access");
        detail.GroupBy(nestedCity, true);
        var obscured = detail.Project(deliveries.Fields.Orders, m => new(m.Id == groupId ? EditMode.Hidden : EditMode.ReadOnly));
        Check(obscured!.Count == 4 && obscured.All(r => r.Group == null) && !detail.CanQuery(nestedCity) &&
            detail.SearchText == "" && !detail.Search("West", site) && detail.Project(deliveries.Fields.Orders)!.Count == 4,
            "parent permission protects child labels and removes the search even after access returns");
        var denied = deliveries.Fields.Orders.ByKey(10).ShipTo.City.Problem("restricted").Target;
        Check(detail.Search("West", nestedCity, site) &&
            detail.Project(deliveries.Fields.Orders, m => new(EditMode.ReadOnly, m.Address != denied),
                key => key != 7)!.Select(r => r.Key).SequenceEqual([8, 9, 10]) && detail.SearchText == "",
            "one denied cell invalidates the whole search before matching, retaining row permissions");

        var scores = ValueDraft.StructureSchema.BeginEdit(new ValueDraft([5, 2, 5], [], []));
        var byValue = scores.RowView(f => f.Scores.Rows);
        byValue.Sort(scores.FieldId(ValueDraft.StructureFields.Scores.All()), false);
        var ordered = byValue.Rows();
        scores.Fields.Scores.Move(2, 0);
        Check(ordered.Select(r => r.Key).SequenceEqual([1, 0, 2]) &&
            byValue.Rows().Select(r => r.Key).SequenceEqual([1, 2, 0]), "positional identity through moves and ties");
        CheckParcelTotals();
        Console.WriteLine("Row views: typed multi-sort, filters, groups, permissions, paste, save");
    }

    private static void CheckParcelTotals()
    {
        var edit = Shipment.StructureSchema.BeginEdit(new Shipment(new(10, 20),
            [new(1, decimal.MinValue, 1), new(2, 5m, 2)], 0m, null));
        var parcels = edit.RowView(f => f.Parcels);
        var columns = Shipment.StructureFields.Parcels.All();
        string total = edit.FieldId(columns.Total), price = edit.FieldId(columns.Price);
        parcels.Sort(total, false);
        parcels.Sort(price, true, append: true);
        Check(parcels.Filter(total, "null") && !parcels.Rows().Any(), "minimum parcel amount is available");
        var first = edit.Fields.Parcels.ByKey(1);
        first.Quantity.Set(2);
        Check(parcels.Rows().Select(r => r.Key).SequenceEqual([2, 1]) && parcels.SortPriority(price) == -1 &&
            parcels.SortPriority(total) == 0 && parcels.FilterText(total) == "" && !parcels.CanQuery(total),
            "overflow drops only the unavailable total, retaining the price order");
        first.Price.Set(4m);
        Check(parcels.Project(edit.Fields.Parcels)!.Count == 2 && parcels.Filter(total, "=8") && parcels.Rows().Single().Key == 1,
            "correcting the price restores the calculated column");
    }

    internal static void Measure()
    {
        foreach (int count in new[] { 50, 10_000 })
        {
            var edit = Shipment.StructureSchema.BeginEdit(new Shipment(new(0, 1),
                [.. Enumerable.Range(0, count).Select(i => new Parcel(i, i % 43, i % 7 + 1))], 0, null));
            var fields = Shipment.StructureFields.Parcels.All();
            string price = edit.FieldId(fields.Price), quantity = edit.FieldId(fields.Quantity);
            var typed = edit.RowView(f => f.Parcels, row => (row.Price.Value, -row.Quantity.Value),
                descending: false, filter: row => row.Price.Value >= 10m);
            var headers = edit.RowView(f => f.Parcels);
            headers.Filter(price, ">=10");
            headers.Sort(price, false);
            headers.Sort(quantity, true, append: true);
            headers.GroupBy(quantity, true);
            (int, string?)[] Direct() => typed.Rows().GroupBy(r => r.Fields.Quantity.Value)
                .SelectMany(group =>
                {
                    string heading = $"{group.Key} ({group.Count()})";
                    return group.Select(row => (row.Key, (string?)heading));
                }).ToArray();
            (int, string?)[] Interactive() => headers.Rows().Select(row => (row.Key, row.Group)).ToArray();
            Check(Direct().SequenceEqual(Interactive()), "different keys, order or group headings");
            MeasureQuery("typed", Direct);
            MeasureQuery("headers", Interactive);
            var prices = Enumerable.Range(10, 100).Select(i => i.ToString(CultureInfo.InvariantCulture)).ToArray();
            Check(headers.FilterAny(price, prices) && Direct().SequenceEqual(Interactive()),
                "100 selected prices must preserve the same matches, sort and groups");
            MeasureQuery("100 values", Interactive);

            var rows = edit.RowView(f => f.Parcels).Rows();
            var conversions = new EditConversions();
            static EditAccess Allow() => new(EditMode.Editable);
            int BindCells()
            {
                int length = 0;
                foreach (var row in rows)
                {
                    length += conversions.Bind(row.Fields.Price, Allow, CultureInfo.InvariantCulture).Text!.Length;
                    length += conversions.Bind(row.Fields.Quantity, Allow, CultureInfo.InvariantCulture).Text!.Length;
                }
                return length;
            }
            Check(BindCells() == Enumerable.Range(0, count).Sum(i => i % 43 < 10 ? 2 : 3), "price and quantity lengths");
            MeasureQuery("bind and format two cells per row", BindCells);

            void MeasureQuery<T>(string name, Func<T> query)
            {
                int iterations = count == 50 ? 200 : 10;
                for (int i = 0; i < 3; i++) query();
                long bytes = GC.GetAllocatedBytesForCurrentThread();
                long start = Stopwatch.GetTimestamp();
                for (int i = 0; i < iterations; i++) query();
                var elapsed = Stopwatch.GetElapsedTime(start);
                bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
                Console.WriteLine($"Row view {name} {count}: {elapsed.TotalMilliseconds / iterations:F3} ms, {bytes / iterations} B");
            }
        }
    }
}
