using BusinessDataManagement;
using ConfigurationEditor;
using Factories;
using Immutive.StructuralView.Editing;
using S = ConfigurationEditor.Draft;
using O = BusinessDataManagement.Draft;
using Q = P4a.Edit<ConfigurationEditor.QueueRule>;
using L = P4a.Edit<BusinessDataManagement.Line>;

namespace P4a;

internal static class Contracts
{
    internal static readonly Mode[] Modes = [Mode.A, Mode.B, Mode.C, Mode.D];
    private static int checks;
    internal static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
        checks++;
    }

    internal static Settings Initial() =>
        Settings.Accept(new(new(2, 10), [new(1, "Exports", 5), new(2, "Notifications", 3)]))!;

    internal static Book Initial(Catalog catalog)
    {
        if (Book.Empty.Add(catalog, 1, new("North", [new(1, 1, 5), new(2, 1, 3)]), out var one) != null ||
            one.Add(catalog, 2, new("South", [new(1, 1, 10)]), out var result) != null)
            throw new InvalidOperationException("Order setup");
        return result;
    }

    internal static void Run(Store store)
    {
        OptionA.Verify();
        OptionB.Verify();
        var config = Initial();
        var book = Initial(store.Catalog);
        foreach (var mode in Modes)
        {
            SettingsCases(mode, config);
            Orders(mode, book, store.Catalog);
            Plans(mode);
            var stock = Allocation.Create(store.Catalog.Get(1)!.OnHand, book.Without(1).Reserved[1], 8);
            foreach (int n in new[] { -1, 0, 1, 4, 5, 30, 31, 64, 65 })
            {
                var budget = Submodels.Pool(mode,config.Pool,4,n);
                var allocation = Submodels.Stock(mode,stock,n);
                Require(n is >= 1 and <= 4 ? budget?.Allocated == n && budget.Capacity == 4 : budget == null, "Budget");
                Require(n is >= 1 and <= 30 ? allocation?.Quantity == n : allocation == null, "Allocation");
            }
            Wide.Verify(mode);
        }
        var session = S.StructureSchema.BeginEdit(config.Edit());
        var removed = session.Fields.Queues.ByKey(2).Slots;
        session.Fields.Queues.Remove(2);
        try { removed.Set(4); throw new Exception("Deleted row was writable"); }
        catch (InvalidOperationException) { Require(beforeUnchanged(), "Deleted reference"); }
        var rows = session.Fields.Queues;
        rows.Add(new(7, "A", 1));
        var first = rows.ByKey(7).Slots;
        rows.Remove(7);
        rows.Add(new(7, "B", 3));
        try { first.Set(4); throw new Exception("Stale write after key reuse"); }
        catch (InvalidOperationException) { Require(rows.ByKey(7).Slots.Value == 3, "New identity"); }
        bool beforeUnchanged() => session.Fields.Queues.Count == 1 && config == Initial();
        Persistence(store);
        Console.Error.WriteLine($"P4a: {checks} assertions passed");
    }

    private static void SettingsCases(Mode mode, Settings before)
    {
        foreach (int c in new[] { 0, 1, 2, 3, 4, 5, 10, 64, 65 })
        foreach (int a in new[] { 0, 1, 2, 3, 5, 62, 63, 64, 65 })
        foreach (int b in new[] { 0, 1, 2, 3 })
        {
            var draft = new S(new(2, c), [new(1, "Exports", a), new(2, "Notifications", b)]);
            bool valid = c is >= 2 and <= 64 && a >= 1 && b >= 1 && a + b <= c;
            var result = Applications.Update(mode, before, c, [Q.Set(1, a), Q.Set(2, b)], out var error);
            Require((result != null) == valid && result == SettingsChecks.RoundTrip(draft) &&
                (valid ? error == null && result!.Pool.Allocated == a+b : error != null), $"Settings {mode} {c} {a} {b}");
            if (c == 4 && a == 3 && b == 2) Require(error == "Pool.Total(Allocated,Capacity)", "Sibling sum");
            if (c == 65 && a == 1 && b == 1) Require(error == "Pool.RangeAttribute(Capacity)", "Parent range");
            if (c == 64 && a == 64 && b == 1) Require(error == "Pool.RangeAttribute(Allocated)", "Total range");
            if (a == 0) Require(error == "Queues[1].Slots", "Row identity");
        }
        var three = Settings.Accept(new(new(2, 4), [new(1,"A",1), new(2,"B",2), new(3,"C",1)]))!;
        Q[] changed = [Q.Set(1, 3), Q.Set(2, 1)];
        Require(Applications.Update(mode, three, null, changed, out _) == null, "Parent only");
        var applied = Applications.Update(mode, three, 5, changed, out _)!;
        Require(applied.Pool.Allocated == 5 && ReferenceEquals(three.Queues[2], applied.Queues[2]), "Unchanged sibling");
        var arranged = Applications.Update(mode, before, null,
            [Q.Add(new(7, "New", 3)), Q.Move(7, 0), Q.Remove(1), Q.Set(2, 0), Q.Set(2, 2)], out _);
        Require(arranged != null && arranged.Queues.SequenceEqual([new QueueRule(7,"New",3), new QueueRule(2,"Notifications",2)]),
            "Add, move, remove and overwrite");
        Require(Applications.Update(mode, before, 10, [Q.Add(new(4," invalid",1))], out var badName) == null &&
            badName == "Queues[4].Name", "Name before total");
        foreach (var invalid in new Q[][] { [Q.Set(1, 1), Q.Add(new(1,"Again",1))],
                     [Q.Remove(2), Q.Set(2, 1)], [Q.Move(1, -1)],
                     [Q.Remove(2), Q.Add(new(2,"Replacement",3)), Q.Set(2,1)],
                     [Q.Add(new(7,"A",1)), Q.Remove(7), Q.Add(new(7,"B",1)), Q.Set(7,2)] })
        {
            bool rejected = false;
            try { _ = Applications.Update(mode, before, null, invalid, out _); }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException or KeyNotFoundException)
            { rejected = true; }
            Require(rejected && before == Initial(), "Invalid operation must not publish");
        }
        try
        {
            _ = Applications.Update(mode, before, 4, [Q.Set(1,3), Q.Set(2,1)], out _, new(true));
            throw new InvalidOperationException("Cancellation lost");
        }
        catch (OperationCanceledException) { Require(before == Initial(), "Cancellation"); }
        Require(Applications.Update(mode, before, 4, [Q.Set(1,3), Q.Set(2,1)], out _)?.Pool.Allocated == 4 &&
            before == Initial(), "Retry");

        foreach (int n in new[] { 0, 32, 33 })
        {
            var draft = new S(new(2,64), [.. Enumerable.Range(1,n).Select(i => new QueueRule(i, "Job", 1))]);
            Require((Applications.Commit(mode, before, draft, out _) != null) == (n == 32), "Row bound");
        }
    }

    private static void Orders(Mode mode, Book before, Catalog catalog)
    {
        foreach (int a in new[] { 0, 1, 5, 19, 20, 21, 30, 31, 100, 101 })
        foreach (int b in new[] { 0, 1, 3, 10, 11, 29, 30, 100, 101 })
        {
            var result = Applications.Update(mode, before, catalog, [L.Set(1,a), L.Set(2,b)], out var error);
            bool valid = a > 0 && b > 0 && a+b <= 30;
            Require(valid == (result != null) && valid == (error == null), "Order outcome");
            if (valid)
                Require(result!.Reserved[1] == 10+a+b && result.Orders[1].Lines[0].Quantity == a &&
                    result.Orders[1].Lines[1].Quantity == b && ReferenceEquals(before.Orders[2], result.Orders[2]),
                    "Release only this order");
            else if (a == 20 && b == 11) Require(error!.Contains("#1") && error.Contains("31"), "SKU path");
            Require(before.Reserved[1] == 18 && before.Orders[1].Lines[0].Quantity == 5 &&
                before.Orders[1].Lines[1].Quantity == 3, "Original and reservation");
        }
        foreach (int n in new[] { 0, 100, 101 })
        {
            var draft = new O("North", [.. Enumerable.Range(1,n).Select(i => new Line(i, i % 2 == 0 ? 2 : 5, 1))]);
            // Pick two SKUs with at least 50 units each.
            Require((Applications.Commit(mode, before, catalog, draft, out _) != null) == (n == 100), "Line limit");
        }
        foreach (var draft in new O[] { new("North",[new(1,1,1),new(1,1,2)]),
                     new("North",[new(1,2,1),new(2,100001,1)]) })
            Require(Applications.Commit(mode, before, catalog, draft, out _) == null && before.Reserved.Count == 1,
                "Reject duplicate line or late unknown SKU");
    }

    private static void Plans(Mode mode)
    {
        var plan = DeliveryPlan.Create(Dispatch.Create(Service.Standard, null), DeliveryWindow.Create(10,20), 20);
        foreach (var (start,end,deadline,path) in new (int,int,int,string?)[] {
            (30,40,40,null), (30,20,40,"Window.Order"), (30,40,39,"WithinDeadline"), (-1,20,20,"Window.RangeAttribute") })
        {
            var result = Delivery.Move(mode, plan, start, end, deadline, out var error);
            Require(error == path && (result == null) == (path != null) &&
                (result == null || result.Window.Start == start && result.Window.End == end &&
                result.Deadline == deadline && ReferenceEquals(plan.Shipment,result.Shipment)) &&
                plan.Window.Start == 10 && plan.Deadline == 20, $"Delivery {mode} {path}");
        }
        foreach (var (start,end,target) in new[] { (-1,20,"Window.Start"), (10,61,"Window.End") })
        {
            var moved = Delivery.Move(mode, plan, start, end, 60, out var code);
            // Both prototype adapters return only the first code. Recover the member from
            // the exact factory on this cold failure path, never by parsing a translated message.
            Require(moved == null && code == "Window.RangeAttribute" &&
                !DeliveryWindow.TryCreate(start,end,out _,out var failures) &&
                "Window." + failures[0].Members[0] == target, "Ambiguous range");
        }
        _ = Depth.Original10;
        foreach (var failure in new Exception[] { new ArithmeticException(), new OperationCanceledException() })
        {
            Depth.Failure = failure;
            try { _ = Depth.Run10(mode, 2); throw new Exception("Rule exception lost"); }
            catch (Exception e) when (ReferenceEquals(e, failure))
            { Require(Depth.Read(Depth.Original10) == 1, "Exception after child construction"); }
            finally { Depth.Failure = null; }
        }
        Depth.Calls = 0;
        Require(Depth.Read(Depth.Run1(mode, 2)!) == 2 && Depth.Calls == 1, "Depth 1");
        Depth.Calls = 0;
        Require(Depth.Read(Depth.Run3(mode, 2)!) == 2 && Depth.Calls == 3, "Depth 3");
        Depth.Calls = 0;
        Require(Depth.Read(Depth.Run10(mode, 2)!) == 2 && Depth.Calls == 10, "Depth 10");
        Depth.Calls = 0;
        Require(Depth.Run10(mode, 5) == null && Depth.Calls == 10 && Depth.Read(Depth.Original10) == 1,
            "Only the outermost rule rejects");
    }

    private static void Persistence(Store store)
    {
        var writer = new Ledger(store);
        Require(writer.Save(0, new("North",[new(1,1,5),new(2,1,3)])) == null &&
                writer.Save(0, new("South",[new(1,1,10)])) == null, "Persist initial orders");
        var stale = new Ledger(store);
        var old = stale.Current;
        var candidate = Applications.Update(Mode.A, old, store.Catalog, [L.Set(1,20),L.Set(2,10)], out _)!;
        Require(writer.Save(1, candidate.Orders[1].Edit()) == null && writer.Version == 3, "Publish through Ledger");
        var other = Applications.Update(Mode.B, old, store.Catalog, [L.Set(1,19)], out _)!;
        Require(stale.Save(1,other.Orders[1].Edit()) != null && stale.Conflict && ReferenceEquals(old,stale.Current) &&
            stale.Version == 2 && !stale.CanUndo, "Version conflict after local success");
        Require(store.Read(out _, force:true) is (var book, 3) && book.Reserved[1] == 40 &&
            book.Orders[1] == candidate.Orders[1], "Read persisted state");
    }
}
