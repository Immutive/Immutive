using Microsoft.Data.Sqlite;

namespace BusinessDataManagement;

internal static class WorkflowTests
{
    private static void Check(bool ok, string reason)
    {
        if (!ok) throw new InvalidOperationException("Order flow: " + reason);
    }

    private static void Ask(OrderFlow flow, int sku, Permission permission) =>
        Check(flow.State == FlowState.Ask && flow.QuestionSku == sku && flow.Question == permission,
            $"expected {permission} for #{sku}, got {flow.State} {flow.Question} #{flow.QuestionSku}");

    private static Draft Review(OrderFlow flow, string customer, params (int Sku, int Units)[] expected)
    {
        var draft = flow.Proposal ?? throw new InvalidOperationException("Missing proposal");
        Check(flow.State == FlowState.Review && draft.Customer == customer && expected.Length > 0 &&
            draft.Lines.Select(l => (l.Product, l.Quantity)).OrderBy(x => x.Product)
                .SequenceEqual(expected.OrderBy(x => x.Sku)), "review must contain exactly the agreed quantities");
        return draft;
    }

    // Bypass both sessions' cached snapshots. Every successful creation advances the
    // SQLite revision once and adds one order in this fixture.
    private static Book Read(Store store, int expected)
    {
        var (book, version) = store.Read(out int fetched, force: true);
        Check(version == expected && fetched == expected && book.Orders.Count == expected,
            $"expected {expected} committed orders, got {fetched} at revision {version}");
        return book;
    }

    private static void Combinations(Catalog catalog)
    {
        // Three products with three possible levels of stock each. Independently
        // apply every customer's complete answers, then compare the shorter path.
        var draft = new Draft("Team", [new(1, 1, 2), new(2, 2, 2), new(3, 4, 2)]);
        int paths = 0, accepted = 0;
        foreach (int minimum in new[] { 1, 2 })
        for (int layout = 0; layout < 27; layout++)
        {
            int[] free = [layout % 3, layout / 3 % 3, layout / 9];
            var prior = new Draft("Prior", [.. draft.Lines.Select(l =>
                l with { Quantity = catalog.Get(l.Product)!.OnHand - free[l.Id - 1] })]);
            Check(Book.Empty.Add(catalog, 1, prior, out var book) == null, "invalid stock setup");
            var plan = new OrderPlan(catalog, book, draft, minimum);
            for (int mask = 0; mask < 64; mask++)
            {
                bool Fact(int pos) => (mask & (1 << pos)) != 0;
                int[] expected = [.. free.Select((n, i) =>
                    n == 2 || n >= minimum && Fact(2 * i) ? n : Fact(2 * i + 1) ? 0 : -1)];
                bool possible = expected.All(n => n >= 0) && expected.Any(n => n > 0);
                var answers = new List<bool>();
                var asked = new HashSet<int>();
                var path = plan.Evaluate(answers);
                while (path.Question is { } ask)
                {
                    int i = draft.Lines.Single(l => l.Product == path.Pending!.Product.Id).Id - 1;
                    int bit = 2 * i + (ask.Permission == Permission.Reduce ? 0 : 1);
                    Check(asked.Add(bit) && free[i] < 2, "unnecessary or duplicate question");
                    answers.Add(Fact(bit));
                    path = plan.Evaluate(answers);
                }
                Check((path.Pending == null) == possible, "incorrect disposition");
                if (possible)
                {
                    Check(draft.Lines.All(l => path.Chosen[l.Product] == expected[l.Id - 1]),
                        "plan changed an unrelated product");
                    accepted++;
                }
                paths++;
            }
        }
        Console.WriteLine($"PASS 3 products, 27 stock layouts, 2 policies, 64 answer vectors: {accepted}/{paths} feasible");
    }

    private static void LargeOrder(Store store)
    {
        var catalog = store.Catalog;
        var draft = new Draft("Large", [.. Enumerable.Range(1, Book.Limit).Select(i => new Line(i, i, 100))]);
        var samples = new List<(double Ms, long Bytes)>();
        int count = 0;
        for (int trial = -2; trial < 5; trial++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            var plan = new OrderPlan(catalog, Book.Empty, draft, 1);
            var answers = new List<bool>();
            var path = plan.Evaluate(answers);
            while (path.Question != null)
            {
                Check(answers.Count < Book.Limit, "expected at most one positive answer per SKU");
                answers.Add(true);
                path = plan.Evaluate(answers);
            }
            double elapsed = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            Check(path.Pending == null && draft.Lines.All(l => path.Chosen[l.Product] == catalog.Get(l.Product)!.OnHand),
                "incorrect 100-line order");
            count = answers.Count;
            if (trial >= 0) samples.Add((elapsed, bytes));
        }
        Console.WriteLine($"PASS 100 SKUs: plan and {count} positive answers, median of 5: " +
            $"{samples.OrderBy(x => x.Ms).ElementAt(2).Ms:F2} ms / {samples.OrderBy(x => x.Bytes).ElementAt(2).Bytes} B");
        BatchReductions(store, draft);
    }

    private static void BatchReductions(Store store, Draft draft)
    {
        var stock = draft.Lines.Select(l => (Sku: l.Product, Units: store.Catalog.Get(l.Product)!.OnHand)).ToArray();
        int missing = stock.Single(x => x.Units == 0).Sku;
        var reductions = stock.Where(x => x.Units is > 0 and < 100).ToArray();
        var expected = stock.Where(x => x.Units > 0).ToArray();
        var flow = new OrderFlow(store);
        flow.Begin(draft);
        Ask(flow, missing, Permission.Omit);
        Check(flow.ReductionBatch.IsEmpty, "an omission requires a separate decision");
        flow.AcceptReductions(flow.Token);
        Ask(flow, missing, Permission.Omit);
        flow.Answer(true);

        var batch = flow.ReductionBatch;
        Check(batch.Length == 98 && batch.All(r => r.Requested == 100) &&
            batch.Select(r => (r.Product.Id, r.Offer)).SequenceEqual(reductions),
            "list exactly the proposed reductions, excluding omitted and full-quantity products");
        long token = flow.Token;
        flow.AcceptReductions(token);
        var accepted = Review(flow, draft.Customer, expected);
        Check(flow.ReductionBatch.IsEmpty, "no reductions left to approve");
        Read(store, 0);

        flow.Back();
        Ask(flow, reductions[0].Sku, Permission.Reduce);
        Check(flow.AnswerCount == 1 && flow.Chosen(missing) == 0 && flow.ReductionBatch.SequenceEqual(batch),
            "one step must undo the entire batch and preserve the separate omission");
        flow.AcceptReductions(token);
        Check(flow.State == FlowState.Ask && flow.AnswerCount == 1 && flow.ReductionBatch.SequenceEqual(batch),
            "an old click cannot reapprove the same list after undo");

        foreach (var (sku, _) in reductions)
        {
            Ask(flow, sku, Permission.Reduce);
            if (sku == reductions[^1].Sku)
                Check(flow.ReductionBatch.IsEmpty, "a single remaining reduction is not a batch");
            flow.Answer(true);
        }
        var individual = Review(flow, draft.Customer, expected);
        Check(accepted.Lines.SequenceEqual(individual.Lines), "batch and individual approvals must match");
        Read(store, 0);
        Console.WriteLine("PASS 100 SKUs: one omission and 98 reductions in two decisions, undo and individual replay");
    }

    internal static async Task Run()
    {
        using var file = new TestFile();
        var store = new Store(file.Path);
        var observer = new Store(file.Path);
        Check(store.Catalog.Get(1)!.OnHand == 40 && store.Catalog.Get(2)!.OnHand == 71,
            "unexpected fixture stock");
        Combinations(store.Catalog);
        LargeOrder(store);
        var flow = new OrderFlow(store);
        foreach (var draft in new Draft[] {
            Checks.For(), Checks.For(0), Checks.For(101), Checks.For(1) with { Customer = " " },
            new("North", [new(1, Catalog.Size + 1, 1)]), new("North", [new(1, 1, 1), new(1, 2, 1)])
        })
        {
            flow.Begin(draft);
            Check(flow.State == FlowState.Edit && !string.IsNullOrWhiteSpace(flow.Error),
                "invalid input must stay editable with a reason");
        }

        flow.Begin(Checks.For(13, 27));
        Review(flow, "North", (1, 40));
        flow.Edit();
        flow.Begin(Checks.For(13, 28));
        Ask(flow, 1, Permission.Reduce);
        Check(flow.Pending is { Requested: 41, Offer: 40 }, "one consent for the sum of duplicate lines");
        await flow.ConfirmAsync(flow.Token);
        Ask(flow, 1, Permission.Reduce);
        flow.Answer(false);
        Check(flow.State == FlowState.Blocked, "cannot omit the only SKU");
        flow.Back();
        Ask(flow, 1, Permission.Reduce);
        flow.Answer(true);
        Review(flow, "North", (1, 40));
        flow.Edit();
        flow.Begin(Checks.For(100, 1));
        Ask(flow, 1, Permission.Reduce);
        Check(flow.Pending is { Requested: 101, Offer: 40 } && flow.AnswerCount == 0,
            "retain the full requested total and discard earlier consent");
        flow.Answer(true);
        Review(flow, "North", (1, 40));
        flow.Edit();

        var request = new Draft("North", [new(11, 1, 13), new(22, 2, 3), new(33, 1, 28)]);
        flow.Begin(request);
        Ask(flow, 1, Permission.Reduce);
        flow.Answer(true);
        Review(flow, "North", (1, 40), (2, 3));
        long superseded = flow.Token;
        flow.Back();
        Ask(flow, 1, Permission.Reduce);
        flow.Answer(false);
        Ask(flow, 1, Permission.Omit);
        flow.Answer(false);
        Check(flow.State == FlowState.Blocked, "cannot drop a line without consent");
        flow.Back();
        Ask(flow, 1, Permission.Omit);
        flow.Answer(true);
        var accepted = Review(flow, "North", (2, 3));
        Check(flow.Token != superseded, "correcting an answer must invalidate the original review");
        await flow.ConfirmAsync(superseded);
        Review(flow, "North", (2, 3));
        Read(observer, 0);
        long token = flow.Token;
        await Task.WhenAll(flow.ConfirmAsync(token), flow.ConfirmAsync(token));
        Check(flow.State == FlowState.Saved && flow.SavedId > 0, "save the accepted order once");
        await flow.ConfirmAsync(flow.Token);
        var initial = Read(observer, 1);
        var first = initial.Orders[flow.SavedId];
        Check(first.Customer == accepted.Customer && first.Lines.SequenceEqual(accepted.Lines) &&
            initial.Reserved.Count == 1 && initial.Reserved[2] == 3, "only the reviewed SKU is reserved");

        // The stale proposal omitted SKU 1. Reloading that proposal instead of the
        // original request would silently skip the customer's decision about SKU 1.
        var next = new OrderFlow(store);
        next.Begin(request with { Customer = "South" });
        Ask(next, 1, Permission.Reduce);
        next.Answer(false);
        Ask(next, 1, Permission.Omit);
        next.Answer(true);
        Review(next, "South", (2, 3));
        long stale = next.Token;
        var peer = new Ledger(observer);
        Check(peer.Save(0, Checks.For(7) with { Customer = "West" }) == null, "independent reservation");
        var concurrent = peer.Current.Orders[peer.Selected];
        await next.ConfirmAsync(stale);
        Check(next.State == FlowState.Conflict, "revision conflict must require a new decision");
        var during = Read(observer, 2);
        Check(during.Orders[first.Id] == first && during.Orders[concurrent.Id] == concurrent,
            "a conflict must leave both existing orders unchanged");
        await next.ReloadAsync();
        Ask(next, 1, Permission.Reduce);
        Check(next.Pending is { Requested: 41, Reserved: 7, Offer: 33 } && next.AnswerCount == 0,
            "recompute the original request against the competing order without reusing consent");
        next.Answer(true);
        var revised = Review(next, "South", (1, 33), (2, 3));
        Check(stale != next.Token, "reload must invalidate the stale review");
        await next.ConfirmAsync(stale);
        Review(next, "South", (1, 33), (2, 3));
        Read(observer, 2);
        await next.ConfirmAsync(next.Token);
        Check(next.State == FlowState.Saved, "save the revised order");
        var final = Read(observer, 3);
        var saved = final.Orders[next.SavedId];
        Check(saved.Customer == revised.Customer && saved.Lines.SequenceEqual(revised.Lines) &&
            final.Orders[first.Id] == first && final.Orders[concurrent.Id] == concurrent &&
            final.Reserved.Count == 2 && final.Reserved[1] == 40 && final.Reserved[2] == 6,
            "the revised proposal and both prior orders must survive a fresh SQLite read");

        var sold = new OrderFlow(store);
        sold.Begin(Checks.For(1));
        Check(sold.State == FlowState.Blocked, "a sold-out single SKU cannot become an empty order");
        sold.Edit();
        sold.Begin(request);
        Ask(sold, 1, Permission.Omit);
        sold.Answer(true);
        Review(sold, "North", (2, 3));
        sold.Edit();
        sold.Begin(new("East", [new(1, 1, 1), new(2, 2, 100)]));
        // Refuse all reductions and allow all omissions, in either question order.
        for (int i = 0; i < 3 && sold.State == FlowState.Ask; i++)
            sold.Answer(sold.Question == Permission.Omit);
        Check(sold.State == FlowState.Blocked, "never propose an empty order");
        await sold.ConfirmAsync(sold.Token);
        Check(Read(observer, 3).Orders.SequenceEqual(final.Orders), "a blocked order cannot write");
        await FailedInsert(file.Path, store, observer, final);
        Console.WriteLine("PASS order flow: grouped demand, consent, correction, stale and duplicate confirmation, SQLite conflict, reapproval and failed insert");
    }

    private static async Task FailedInsert(string path, Store store, Store observer, Book before)
    {
        var pending = new OrderFlow(store);
        pending.Begin(new("East", [new(1, 2, 1)]));
        Review(pending, "East", (2, 1));
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder
            { DataSource = path, Pooling = false }.ToString());
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = "CREATE TRIGGER reject BEFORE INSERT ON orders BEGIN SELECT RAISE(ABORT,'test'); END";
        command.ExecuteNonQuery();
        long token = pending.Token;
        await pending.ConfirmAsync(token);
        Check(pending.State == FlowState.Uncertain && pending.SavedId == 0 &&
            pending.Proposal == null && !string.IsNullOrWhiteSpace(pending.Error),
            "do not claim success after storage failure");
        command.CommandText = "DROP TRIGGER reject";
        command.ExecuteNonQuery();
        // The storage fault is gone. Neither a delayed event nor a fresh token may retry.
        await pending.ConfirmAsync(token);
        await pending.ConfirmAsync(pending.Token);
        await pending.ReloadAsync();
        pending.Edit();
        Check(pending.State == FlowState.Uncertain && Read(observer, 3).Orders.SequenceEqual(before.Orders),
            "an unconfirmed create must leave prior orders intact and prohibit retries");
    }
}
