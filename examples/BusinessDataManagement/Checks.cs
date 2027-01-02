using System.Globalization;
using Microsoft.Data.Sqlite;

namespace BusinessDataManagement;

internal static class Checks
{
    private static int count;
    internal static void Require(bool condition, string reason)
    {
        if (!condition) throw new InvalidOperationException(reason);
        count++;
    }

    internal static Draft For(params int[] quantities) =>
        new("North", [.. quantities.Select((q, i) => new Line(i + 1, 1, q))]);

    private static void CheckSkuFormat(Catalog products, Book book)
    {
        var previous = CultureInfo.CurrentCulture;
        var item = products.Get(120)!;
        try
        {
            foreach (var (positive, negative) in new[] { ("+", "-"), ("1", "-"), ("+", "1") })
            {
                var culture = (CultureInfo)CultureInfo.InvariantCulture.Clone();
                culture.NumberFormat.PositiveSign = positive;
                culture.NumberFormat.NegativeSign = negative;
                CultureInfo.CurrentCulture = culture;
                foreach (var text in new[] { "120", "#120", "  #00120  " })
                {
                    var page = products.Search(book, new(text), 0);
                    Require(page.Count == 1 && page.Rows is [var match] && match == item &&
                        page.Groups[item.Group].Available == book.Available(item),
                        $"Exact SKU {text} remains product 120 with signs {positive}/{negative}");
                }
                Require(products.Search(book, new("#120", (item.Group + 1) % Catalog.Groups.Length), 0).Count == 0,
                    "Group filter applies to exact SKU");
                Require(products.Search(book, new("#100001"), 0).Count == 0, "Missing SKU stays missing");
            }
        }
        finally { CultureInfo.CurrentCulture = previous; }
    }

    public static async Task Run()
    {
        using var file = new TestFile();
        var store = new Store(file.Path);
        var book = new Ledger(store);
        var stale = new Ledger(store);
        var products = store.Catalog;
        var stock = products.Get(1)!.OnHand;
        Require(stock >= 4 && products.Get(0) == null && products.Get(100001) == null, "Product boundaries");
        var first = products.Search(book.Current, new(), 0);
        Require(first.Count == 100000 && first.Rows.Length == Query.Size &&
            first.Groups.Sum(g => g.Count) == 100000, "Full set, page and grouping");
        var last = products.Search(book.Current, new(), 99999);
        Require(last.Rows.Last().Id == 100000 && last.Index == last.Pages - 1, "Last page");
        Require(products.Search(book.Current, new("100000"), 0).Rows.Single().Id == 100000, "SKU search");
        Require(products.Search(book.Current, new("1", Sort: Sort.HighPrice), 0).Rows.Single().Id == 1,
            "A short SKU is not a substring of product names");
        Require(products.Search(book.Current, new("#100"), 0).Rows.Single().Id == 100, "Displayed SKU");
        Require(products.Search(book.Current, new("0"), 0).Count == 0, "Missing SKU");
        Require(products.Search(book.Current, new("Nothing here"), 9).Rows.Length == 0, "Empty page");
        CheckSkuFormat(products, book.Current);
        CheckLineActions(products);

        var filter = products.Search(book.Current, new("slate", 0, true, Sort.HighPrice), 0);
        var expected = Enumerable.Range(1, Catalog.Size).Select(i => products.Get(i)!)
            .Where(p => p.OnHand > 0 && p.Group == 0 && p.Name.Contains("Slate"))
            .OrderByDescending(p => p.Price).ThenByDescending(p => p.Id).ToArray();
        Require(filter.Rows.SequenceEqual(expected.Take(Query.Size)) && filter.Count == expected.Length &&
            filter.Groups[0].Value == expected.Sum(p => (long)p.Price * p.OnHand), "Filter and subtotal before paging");

        // Non-adjacent keys identify one violation, even after moving or replacing a row.
        var totals = new Book.LineTotals();
        Require(totals.Include(11, 1, 13) && totals.Include(22, 2, 1) && totals.Include(33, 1, 28), "Convertible lines");
        var issue = totals.Check(products, Book.Empty).Single();
        Require(issue is { Code: "Stock", Requested: 41, Available: 40 } &&
            issue.Rules.Single().Members.SequenceEqual(["Reserved", "Quantity", "OnHand"]) &&
            issue.Paths.Select(path => path[1].Key).SequenceEqual([11, 33]) &&
            issue.Paths.All(path => path[0].MemberId == nameof(Draft.Lines) && path[2].MemberId == nameof(Line.Quantity)),
            "One group, two quantity targets and independent message arguments");
        var mixed = new Book.LineTotals();
        mixed.Include(31, 1, 60);
        mixed.Include(7, 2, null);
        mixed.Include(8, 1, 41);
        mixed.Include(9, 2, 100);
        mixed.Include(10, null, 1);
        var excess = mixed.Check(products, Book.Empty).Single();
        Require(excess.Requested == 101 && excess.Rules is [{ Code: "RangeAttribute", Members: ["Quantity"] },
            { Code: "Stock" }] && excess.Paths.Select(path => path[1].Key).SequenceEqual([31, 8]),
            "An incomplete group stays unknown while the independent sum keeps both failures");
        foreach (int replacement in new[] { 10, 11 })
        {
            Require(Book.Empty.Add(products, 1, For(10), out var other) == null, "Independent reservation");
            Require(other.Add(products, 2, For(5, 3), out var original) == null, "Old reservation");
            var basis = original.Without(2);
            var error = basis.Add(products, 2, For(20, replacement), out var updated);
            Require((error == null) == (replacement == 10) && original.Reserved[1] == 18 && original.Orders.Count == 2 &&
                (replacement == 10 ? updated.Reserved[1] == 40 : ReferenceEquals(updated, basis)),
                "Exclude the old order, retain the original on rejection");
        }

        var snapshot = book.Current;
        CheckReplacement(products);
        foreach (var bad in new Draft[] {
            For(), For(0), For(-1), For(101), For(stock, 1), For(int.MaxValue, 2), For(1) with { Customer = " " },
            new("A", [new(1, 1, 1), new(1, 2, 1)]), new("A", [new(1, 100001, 1)]),
            new("A", [new(1, 1, 2), new(2, 0, 1)]), new("A", default) })
        {
            Require(book.Save(0, bad) != null && book.Current == snapshot && !book.CanUndo, "Invalid transaction");
        }
        Require(book.Save(0, For(stock - 1, 1)) == null && book.Current.Reserved[1] == stock, "Two lines exactly at limit");
        long id = book.Current.Orders.Single().Key;
        Require(book.Save(0, For(1)) != null, "A second customer cannot oversell");
        Require(stale.Save(0, For(1)) != null && !stale.CanUndo, "A stale writer cannot commit");
        Require(book.Save(id, For(1, 1)) == null && book.Current.Reserved[1] == 2, "Exclude previous order");
        Require(book.Save(0, For(stock - 2)) == null && book.Current.Reserved[1] == stock, "Two orders exactly at limit");
        var beforeReplacement = book.Current;
        long beforeReplacementVersion = book.Version;
        Require(book.Save(id, For(2, 1)) != null && ReferenceEquals(book.Current, beforeReplacement) &&
            book.Version == beforeReplacementVersion, "Failed replacement preserves all orders, stock and revision");
        Require(book.Delete(id) == null && book.Current.Reserved[1] == stock - 2, "Delete releases only its lines");
        // The preceding save touched a different order. Check the row on disk through another store.
        var observer = new Ledger(new Store(file.Path));
        Require(book.Move(-1) == null && book.Selected == id && book.Current.Reserved[1] == stock &&
            observer.Reload(0) == null && observer.Current.Orders.SequenceEqual(book.Current.Orders),
            "Undo restores the deleted key");
        var before = book.Version;
        Require(book.Save(id, For(1, 1)) == null && book.Version == before && book.CanRedo, "Equal lines preserve redo");
        Require(book.Move(1) == null && book.Selected == 0 && !book.Current.Orders.ContainsKey(id) &&
            observer.Reload(0) == null && observer.Current.Orders.SequenceEqual(book.Current.Orders),
            "Redo removes the same key");
        Require(book.Move(-1) == null && book.Save(id, For(1)) == null && !book.CanRedo, "Fork history");
        var restored = new Ledger(new Store(file.Path));
        Require(restored.Current.Orders.SequenceEqual(book.Current.Orders) &&
            restored.Current.Reserved[1] == stock - 1 && !restored.CanUndo, "Reopen SQLite");
        var page = products.Search(book.Current, new(), 0);
        Require(first.Groups.Sum(g => g.Available) - page.Groups.Sum(g => g.Available) == stock - 1, "Aggregate change");
        Require(restored.Save(id, For(1)) == null && restored.Selected == id && !restored.CanUndo,
            "Select the correct order even when re-saving the same values");
        Require(book.Save(id, For(2)) == null && restored.Delete(id) != null, "Concurrent delete conflict");
        Require(restored.Save(id, For(1)) != null, "No-op cannot conceal a stale writer");
        Require(book.Move(-1) == null && restored.Delete(id) != null, "ABA version cannot be reused");

        using var file2 = new TestFile();
        var exact = new Ledger(new Store(file2.Path));
        Require(exact.Save(0, For(13)) == null && exact.Save(0, For(10, 18)) != null &&
            exact.Save(0, For(10, 17)) == null, "Contract Analysis witness, 13 reserved and 27 requested");
        await RebalanceLines(exact, file2.Path);
        for (int i = 0; i < 22; i++) Require(exact.Save(exact.Selected, For(1 + i)) == null, "Repeated edit");
        for (int i = 0; i < 20; i++) Require(exact.Move(-1) == null, "20 undo steps");
        Require(!exact.CanUndo && exact.Move(-1) != null && exact.CanRedo, "Bounded history");

        // A failure after the revision increment must roll back both the disk and the live cursor.
        using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder
            { DataSource = file2.Path, Pooling = false }.ToString()))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "CREATE TRIGGER reject BEFORE INSERT ON orders BEGIN SELECT RAISE(ABORT,'test'); END";
            command.ExecuteNonQuery();
            long old = exact.Version;
            var start = exact.Current;
            long selected = exact.Selected;
            Require(exact.Save(exact.Selected, For(10)) != null && exact.Version == old && exact.CanRedo,
                "Rollback leaves cursor intact");
            Require(exact.Move(1) != null && exact.Version == old && exact.Selected == selected &&
                ReferenceEquals(exact.Current, start) && !exact.CanUndo && exact.CanRedo,
                "Failed redo leaves the first retained snapshot selected");
            var after = new Ledger(new Store(file2.Path));
            Require(after.Version == old && after.Current.Orders.SequenceEqual(exact.Current.Orders), "Rollback on disk");
            command.CommandText = "DROP TRIGGER reject";
            command.ExecuteNonQuery();
            Require(exact.Move(1) == null && exact.Current.Orders[selected].Lines.Single().Quantity == 3,
                "Retry advances exactly one change after I/O failure");
        }

        CheckOrderPages();
        UnconfirmedCreate();
        Comparison.Verify();
        Console.WriteLine($"PASS {count} catalogue, ordering, isolation, history and comparison checks");
    }

    private static void CheckLineActions(Catalog products)
    {
        var original = new Draft("North", [new(11, 1, 13), new(22, 2, 1), new(33, 1, 26)]);
        var edit = Draft.StructureSchema.BeginEdit(original);
        edit.EnableHistory(30);
        bool busy = false, available = true;
        using var lines = new LineActions(edit, products, () => busy, _ => available);
        var first = lines.Current;
        int changes = 0;
        edit.Changed += (_, _) => changes++;
        var rows = edit.Fields.Lines;
        lines.Increase(first);
        Require(changes == 1 && edit.TryBuild(out var candidate, out _) &&
            candidate.Lines.SequenceEqual([new Line(11, 1, 14), new(22, 2, 1), new(33, 1, 27)]) &&
            Book.Empty.Add(products, 1, candidate, out _) != null && edit.Original == original,
            "Increment all matching lines together, keep excess stock in the draft");
        Require(edit.Undo() && !edit.CanUndo && !edit.HasChanges && edit.CanRedo, "Single-step line undo");
        lines.Increase(first);
        lines.Remove(first);
        lines.Move(first, 1);
        lines.Duplicate(first);
        Require(changes == 2 && edit.Redo() && edit.Undo(), "Commands from before undo cannot edit its result");
        lines.Select(lines.Current, 33);
        var selected = lines.Current;
        busy = true;
        lines.Increase(selected);
        lines.Move(selected, -1);
        lines.Remove(selected);
        lines.Duplicate(selected);
        busy = false;
        available = false;
        lines.Duplicate(selected);
        available = true;
        Require(changes == 4 && !edit.HasChanges && edit.CanRedo, "Queued commands recheck access");

        var quantity = rows.ByKey(33).Quantity;
        quantity.SetInput("oops", _ => (false, 0));
        var invalid = lines.Current;
        lines.Increase(invalid);
        lines.Duplicate(invalid);
        Require(changes == 5 && rows.ByKey(11).Quantity.Value == 13 && quantity.InvalidText == "oops" &&
            edit.Undo() && !edit.CanUndo && edit.Redo(), "No partial increment or clone of the last typed quantity");
        quantity.Set(100);
        lines.Increase(lines.Current);
        Require(quantity.Value == 100 && rows.ByKey(11).Quantity.Value == 13 && edit.Undo() &&
            quantity.InvalidText == "oops", "A capped last target blocks the whole group");
        quantity.Set(3);
        lines.Duplicate(lines.Current);
        Require(rows.Keys().SequenceEqual([11, 22, 33, 34]) && rows.ByKey(34).Quantity.Value == 3,
            "The duplicate has its own key and the edited quantity");
        lines.Move(lines.Current, -1);
        Require(rows.Keys().SequenceEqual([11, 22, 34, 33]) && edit.Undo() && edit.Undo() &&
            rows.Keys().SequenceEqual([11, 22, 33]), "Move and duplicate are separate history entries");

        // A blur precedes the click on the wire. The new selection is explicit,
        // whereas a command targeting the old group must never follow that change.
        var beforeBlur = lines.Current;
        edit.Fields.Customer.Set("East");
        lines.Select(beforeBlur, 22);
        lines.Remove(beforeBlur);
        Require(lines.Current.Id == 22 && rows.Count == 3, "Keep an explicit selection across an unrelated blur");
        var beforeRemove = lines.Current;
        lines.Remove(beforeRemove);
        lines.Add(beforeRemove, products.Get(2)!);
        Require(rows.Keys().SequenceEqual([11, 33, 35]) && lines.Current.Id == 35,
            "A queued catalogue addition uses the current free key");
        var added = lines.Current;
        rows.ByKey(33).Product.SetInput("oops", _ => (false, 0));
        lines.Increase(lines.Current);
        Require(rows.ByKey(35).Quantity.Value == 1 && rows.ByKey(33).Product.InvalidText == "oops",
            "An unreadable SKU cannot be silently left out of an increase");
        edit.ObserveExternal(original with { Customer = "South" });
        Require(edit.ReloadExternal(), "Replace the draft baseline");
        lines.Add(added, products.Get(2)!);
        lines.Select(added, 33);
        Require(!edit.HasChanges && !edit.CanUndo && lines.Current.Id == 11,
            "A different baseline invalidates even additions and explicit selections");

        var full = Draft.StructureSchema.BeginEdit(For(Enumerable.Repeat(1, 100).ToArray()));
        full.EnableHistory(2);
        using var all = new LineActions(full, products, () => false, _ => true);
        all.Duplicate(all.Current);
        all.Add(all.Current, products.Get(2)!);
        Require(!full.HasChanges && !full.CanUndo, "Neither add nor duplicate exceeds 100 lines");
        all.Increase(all.Current);
        Require(full.TryBuild(out var many, out _) && many.Lines.All(l => l.Quantity == 2) &&
            full.Undo() && !full.HasChanges, "Increment includes lines outside the current page");
    }

    private static void CheckReplacement(Catalog products)
    {
        Require(Book.Empty.Add(products, 1, For(5, 3), out var one) == null, "Existing allocation");
        Require(one.Add(products, 2, For(10), out var old) == null, "Independent allocation");
        // The other order holds 10 of 40. Replacement may use 30, regardless of its old 8.
        for (int units = 1; units <= 40; units++)
        {
            var error = old.WithOrder(products, 1, For(units), out var state);
            Require(units <= 30
                ? error is null && state.Reserved[1] == units + 10 && state.Orders[1].Lines.Single().Quantity == units &&
                    ReferenceEquals(old.Orders[2], state.Orders[2])
                : error != null && ReferenceEquals(old, state) && state.Reserved[1] == 18,
                $"Replacement of order 1 by {units} units");
        }

        Draft Change(int units) => new("North", [new(41, 1, 20), new(5, 2, 1), new(7, 1, units)]);
        foreach (var draft in new[] { Change(11), Change(10) with { Lines = [new(5, 2, 1), new(7, 1, 31)] },
                 new Draft("North", [new(41, 1, 1), new(5, 100001, 1)]),
                 new Draft("North", [new(7, 1, 1), new(7, 2, 1)]), For(0), new Draft("North", default) })
            Require(old.WithOrder(products, 1, draft, out var rejected) != null &&
                ReferenceEquals(old, rejected) && rejected.Reserved[1] == 18 && !rejected.Reserved.ContainsKey(2) &&
                rejected.Orders[1].Lines.SequenceEqual(For(5, 3).Lines), "Reject without releasing or partly reserving");
        Require(old.WithOrder(products, 1, Change(10), out var next) == null &&
            next.Reserved[1] == 40 && next.Reserved[2] == 1 &&
            next.Orders[1].Lines.SequenceEqual(Change(10).Lines) &&
            ReferenceEquals(old.Orders[2], next.Orders[2]) && old.Reserved[1] == 18, "Replace all lines once");
    }

    private static async Task RebalanceLines(Ledger ledger, string path)
    {
        long order = ledger.Selected;
        long other = ledger.Current.Orders.Keys.Single(key => key != order);
        long before = ledger.Version;
        var original = ledger.Current.Orders[order];
        var edit = Draft.StructureSchema.BeginEdit(original.Edit());
        edit.EnableHistory(5);
        int attempts = 0;
        Task<Draft?> Save(Draft candidate, CancellationToken token)
        {
            attempts++;
            return Task.FromResult(ledger.Save(order, candidate) is null ? candidate : null);
        }

        // The first line alone would oversell the same SKU. Publish both lines and the name together.
        edit.Batch(f =>
        {
            f.Customer.Set("South");
            f.Lines.ByKey(1).Quantity.Set(11);
            f.Lines.ByKey(2).Quantity.Set(16);
        });
        Require(edit.Undo() && !edit.HasChanges && !edit.CanUndo && edit.Redo(), "One change across two lines");
        var writer = new Ledger(new Store(path));
        Require(writer.Save(other, For(12, 1)) == null, "Concurrent edit keeps 13 units reserved");
        Require(!await edit.CommitAsync(Save) && attempts == 1 && ledger.Conflict && ledger.Version == before &&
            ledger.Current.Orders[order] == original && edit.CanUndo && edit.HasChanges,
            "Revision conflict preserves both the order and the complete draft");
        Require(ledger.Reload(order) == null, "Only the other order changed");
        edit.Refresh();
        Require(await edit.CommitAsync(Save) && attempts == 2 && !edit.HasChanges && !edit.CanUndo &&
            ledger.Version == before + 2 && ledger.Current.Reserved[1] == 40, "Retry reserves the final total exactly once");
        Require(writer.Reload(other) == null && writer.Current.Orders[order] is { Customer: "South" } result &&
            result.Lines.SequenceEqual([new Line(1, 1, 11), new Line(2, 1, 16)]) &&
            writer.Current.Orders[other].Lines.SequenceEqual(For(12, 1).Lines) &&
            original.Customer == "North" && original.Lines.SequenceEqual(For(10, 17).Lines),
            "Independent SQLite reader sees both complete orders and the old snapshot remains intact");
    }

    private static void UnconfirmedCreate()
    {
        using var file = new TestFile();
        var store = new Store(file.Path);
        var retry = new Ledger(store);
        var uncertain = new Ledger(store);
        var ordinary = new Ledger(store);
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = file.Path, Pooling = false }.ToString());
        db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "CREATE TRIGGER reject BEFORE INSERT ON orders BEGIN SELECT RAISE(ABORT,'test'); END";
        cmd.ExecuteNonQuery();
        Require(retry.Save(0, For(1)) == Ledger.CreateUnavailable &&
            uncertain.Save(0, For(1)) == Ledger.CreateUnavailable, "Interrupted creates retain their original version");
        cmd.CommandText = "DROP TRIGGER reject";
        cmd.ExecuteNonQuery();
        Require(retry.Reload(0) == null && retry.Version == 0 && retry.Save(0, For(1)) == null &&
            retry.Version == 1 && retry.CanUndo, "Retry after rollback at the same revision");
        var before = uncertain.Current;
        Require(uncertain.Save(0, For(1)) == Ledger.VerifyCreation && !uncertain.Conflict &&
            uncertain.Reload(0) == Ledger.VerifyCreation && uncertain.Reload(0) == Ledger.VerifyCreation &&
            uncertain.Save(0, For(2)) == Ledger.VerifyCreation && uncertain.Version == 0 &&
            ReferenceEquals(uncertain.Current, before) && !uncertain.CanUndo && uncertain.Selected == 0,
            "An identical order in another session does not prove our own success");
        Require(ordinary.Save(0, For(1)) != null && ordinary.Reload(0) == null &&
            ordinary.Version == 1 && ordinary.Current.Orders.Count == 1 && ordinary.Current.Reserved[1] == 1,
            "Known stale creates may refresh without an ambiguous acknowledgement");
        Require(ordinary.Save(0, For(1)) == null && retry.Save(0, For(1)) != null &&
            retry.Reload(0) == null && retry.Version == 2, "Successful retry clears uncertainty");
    }

    private static void CheckOrderPages()
    {
        using var file = new TestFile();
        var store = new Store(file.Path);
        var seed = new Ledger(store);
        Require(seed.Save(0, For(30)) == null, "Oldest order holds 30");
        for (int i = 0; i < 49; i++)
            Require(seed.Save(0, new("Other", [new(1, 2, 1)])) == null, "Fill first page");
        Require(seed.Save(0, For(4, 6)) == null, "Latest order fills stock");
        var sessions = Enumerable.Range(0, 6).Select(_ => new Ledger(store)).ToArray();
        var a = sessions[0];
        var b = sessions[5];
        Require(sessions.All(l => ReferenceEquals(a.Current, l.Current)) && a.Current.Available(store.Catalog.Get(1)!) == 0,
            "Six readers share the same complete snapshot");
        Require(OrderPage.Get(a.Current, 0).Rows.Select(o => o.Id).SequenceEqual(Enumerable.Range(2, 50).Reverse().Select(i => (long)i)) &&
            OrderPage.Get(a.Current, 1).Rows.Single().Id == 1, "50th / 51st order across page boundary");
        Require(a.Save(51, For(5, 6)) != null && !a.CanUndo, "Off-page allocations constrain every line");
        Require(b.Save(1, For(29)) == null && a.Save(51, For(3, 6)) != null && a.Conflict &&
            a.Version == 51 && !a.CanUndo && a.Current.Orders[1].Lines[0].Quantity == 30, "Off-page edit rejects a stale writer");
        Require(a.Reload(51) == null && !a.Conflict && a.Current.Available(store.Catalog.Get(1)!) == 1 &&
            a.Save(51, For(3, 6)) == null && a.Current.Available(store.Catalog.Get(1)!) == 2, "Refresh and retry");
        var reference = new Ledger(new Store(file.Path));
        Require(reference.Current.Orders.SequenceEqual(a.Current.Orders) && reference.Current.Reserved.Count == 2 &&
            reference.Current.Reserved[1] == 38 && reference.Current.Reserved[2] == 49, "Full persisted snapshot");
        Require(sessions[1].Save(1, For(30)) != null && sessions[1].Reload(1) != null && sessions[1].Version == 51,
            "A changed order cannot be rebased, even on an equal draft");
        Require(a.Delete(1) == null && OrderPage.Get(a.Current, 1) is { Index: 0, Pages: 1 } &&
            b.Delete(1) != null && b.Reload(1) != null, "Clamp after deletion and preserve stale target");
        Require(a.Move(-1) == null && OrderPage.Get(a.Current, 1).Rows.Single().Id == 1 &&
            a.Move(1) == null && a.Save(0, For(1)) == null && OrderPage.Get(a.Current, 0).Rows[0].Id == 57 &&
            OrderPage.Get(a.Current, 1).Rows.Single().Id == 2, "Gaps after undo, redo and insert");
        // A separate Store commits on a different connection, without updating our cache.
        var peer = new Ledger(new Store(file.Path));
        Require(peer.Save(57, For(30)) == null && a.Save(51, For(5, 6)) != null && a.Conflict &&
            a.Reload(51) == null && a.Version == 58 && a.Save(51, For(5, 6)) != null &&
            !a.Conflict && a.Save(51, For(4, 6)) == null, "External refresh invalidates a previously valid allocation");
        static void Execute(string path, string sql)
        {
            using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
            db.Open();
            using var cmd = db.CreateCommand();
            cmd.CommandText = sql;
            cmd.ExecuteNonQuery();
        }

        Execute(file.Path, "UPDATE orders SET data='{' WHERE id=2; UPDATE revision SET version=60");
        var before = a.Current;
        Require(a.Reload(51) != null && a.Version == 59 && a.CanUndo && ReferenceEquals(a.Current, before),
            "Malformed JSON leaves the circuit intact");
        using var replacement = new TestFile();
        _ = new Store(replacement.Path);
        Execute(replacement.Path, "UPDATE revision SET version=59");
        File.Copy(replacement.Path, file.Path, true);
        Require(a.Save(0, new("Other", [new(1, 2, 1)])) != null && a.Reload(0) != null,
            "A matching revision in another file is not current");

        // SQLite would promote MAX_INT + 1 to REAL, which cannot be read as a revision.
        Execute(file.Path, $"UPDATE revision SET version={long.MaxValue - 1}");
        var last = new Ledger(new Store(file.Path));
        Require(last.Save(0, For(1)) == null && last.Version == long.MaxValue &&
            last.Selected == long.MaxValue, "Last representable revision");
        var snapshot = last.Current;
        Require(last.Delete(last.Selected) != null && last.Move(-1) != null && last.CanUndo &&
            last.Save(last.Selected, For(2)) != null && last.Save(0, For(3)) != null &&
            last.Selected == long.MaxValue && last.Version == long.MaxValue && ReferenceEquals(last.Current, snapshot),
            "Exhausted revisions must leave selection, history and orders intact");
        var reopened = new Ledger(new Store(file.Path));
        Require(reopened.Version == long.MaxValue && reopened.Current.Orders.SequenceEqual(snapshot.Orders),
            "Revision and data remain readable at the limit");
    }
}

internal sealed class TestFile : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"business-{Guid.NewGuid():N}.db");
    public void Dispose() => File.Delete(Path);
}
