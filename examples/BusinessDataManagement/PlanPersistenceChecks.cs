using Microsoft.Data.Sqlite;

namespace BusinessDataManagement;

internal static class PlanPersistenceChecks
{
    private static void Check(bool ok, string reason)
    {
        if (!ok) throw new InvalidOperationException("Plan persistence: " + reason);
    }

    private static void Ask(PlanSession session, string action)
    {
        Check(session.Stage == PlanStage.Ask && session.Proposal == null && session.SavedId == 0 &&
            session.Steps.Where(s => s.Active).Select(s => s.Id).SequenceEqual([action]),
            $"expected {action} awaiting consent, got {session.Stage}");
    }

    private static Draft Review(PlanSession session, params (int Sku, int Units)[] expected)
    {
        var draft = session.Proposal ?? throw new InvalidOperationException("Missing proposal");
        Check(session.Stage == PlanStage.Review && session.SavedId == 0 &&
            draft.Lines.Select(l => (l.Product, l.Quantity)).OrderBy(x => x.Product)
                .SequenceEqual(expected.OrderBy(x => x.Sku)), "review must match all and only agreed quantities");
        return draft;
    }

    // All writes in this fixture are creates. Read SQLite independently of both ledgers.
    private static Book Read(Store observer, params Draft[] expected)
    {
        var (book, version) = observer.Read(out int fetched, force: true);
        Check(version == expected.Length && fetched == expected.Length && book.Orders.Count == expected.Length,
            $"expected {expected.Length} orders, read {fetched} at revision {version}");
        for (int i = 0; i < expected.Length; i++)
        {
            var order = book.Orders[i + 1];
            Check(order.Customer == expected[i].Customer && order.Lines.SequenceEqual(expected[i].Lines),
                $"order #{i + 1} differs from the confirmed proposal");
        }
        return book;
    }

    private static async Task SaveOnce(PlanSession session, long id)
    {
        long token = session.Token;
        await Task.WhenAll(session.ConfirmAsync(token), session.ConfirmAsync(token));
        await session.ConfirmAsync(session.Token);
        Check(session.Stage == PlanStage.Saved && session.SavedId == id && session.Proposal != null,
            $"expected one confirmed order #{id}");
    }

    internal static async Task Run()
    {
        using var file = new TestFile();
        var store = new Store(file.Path);
        var observer = new Store(file.Path);
        var request = new Draft("North", [new(10, 1, 13), new(20, 2, 3), new(30, 1, 28)]);
        var session = new PlanSession(store, new Ledger(store), request, true, OrderDefinition.Standard(1));
        Ask(session, "substitute:1:11");
        long first = session.Token;
        await session.ConfirmAsync(first);
        session.Answer(first, false);
        session.Answer(first, true);
        Ask(session, "reduce:1");
        session.Answer(session.Token, true);
        Review(session, (1, 40), (2, 3));
        long discarded = session.Token;
        session.Back(discarded);
        session.Back(discarded);
        Ask(session, "reduce:1");
        session.Answer(session.Token, false);
        Ask(session, "omit:1");
        long omit = session.Token;
        session.Answer(omit, false);
        await session.ConfirmAsync(session.Token);
        Check(session.Stage == PlanStage.Blocked && session.Proposal == null && session.SavedId == 0,
            "refusing every alternative cannot authorize any order");
        session.Back(session.Token);
        session.Answer(omit, true);
        Ask(session, "omit:1");
        session.Answer(session.Token, true);
        await session.ConfirmAsync(discarded);
        Review(session, (2, 3));
        Read(observer);

        // The competing order fits as requested. Use the earlier guided flow (#466)
        // as an independent reference for the exact order persisted by the planner.
        var demand = Checks.For(3, 4) with { Customer = "West" };
        var guide = new OrderFlow(observer);
        guide.Begin(demand);
        var reference = guide.Proposal ?? throw new InvalidOperationException("Missing guided proposal");
        var peer = new PlanSession(observer, new Ledger(observer), demand, true, OrderDefinition.Standard(1));
        Review(peer, (1, 7));
        Read(observer);
        await SaveOnce(peer, 1);
        Read(observer, reference);

        // The stale proposal omitted #1. Replanning must recover the original
        // 41-unit request, discard both refusals, and obtain fresh consent.
        long stale = session.Token;
        await session.ConfirmAsync(stale);
        Check(session.Stage == PlanStage.Conflict && session.SavedId == 0 && session.Proposal == null,
            "conflict must invalidate the reviewed proposal");
        await session.ReloadAsync(stale);
        Check(session.Stage == PlanStage.Conflict, "a stale event cannot trigger a reload");
        Read(observer, reference);
        await session.ReloadAsync(session.Token);
        session.Answer(first, true);
        Ask(session, "substitute:1:11");
        session.Answer(session.Token, true);
        await session.ConfirmAsync(stale);
        Ask(session, "budget");
        Check(session.TotalCents == 24_767, "price before asking about budget");
        await session.ConfirmAsync(session.Token);
        session.Answer(session.Token, false);
        Check(session.Stage == PlanStage.Blocked, "budget refusal");
        Read(observer, reference);
        session.Back(session.Token);
        Ask(session, "budget");
        session.Answer(session.Token, true);
        Check(session.Steps.Count(s => s.Id == "price" && s.Done) == 1, "preserve computed price");
        var revised = Review(session, (1, 33), (2, 3), (11, 8));
        Check(revised.Customer == request.Customer, "reload changed the customer");
        Read(observer, reference);
        await SaveOnce(session, 2);
        var final = Read(observer, reference, revised);
        Check(final.Reserved.Count == 3 && final.Reserved[1] == 40 && final.Reserved[2] == 3 &&
            final.Reserved[11] == 8, "only confirmed lines may reserve stock");
        await FailedInsert(file.Path, store, observer, reference, revised);
        Console.WriteLine("PASS planned orders: refusal, stale events, guided equivalence, conflict, reapproval, duplicate confirmation and failed SQLite insert");
    }

    private static async Task FailedInsert(string path, Store store, Store observer, params Draft[] before)
    {
        var draft = new Draft("East", [new(1, 2, 1)]);
        var session = new PlanSession(store, new Ledger(store), draft, true, OrderDefinition.Standard(1));
        Review(session, (2, 1));
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder
            { DataSource = path, Pooling = false }.ToString());
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = "CREATE TRIGGER reject BEFORE INSERT ON orders BEGIN SELECT RAISE(ABORT,'test'); END";
        command.ExecuteNonQuery();
        long token = session.Token;
        await session.ConfirmAsync(token);
        Check(session.Stage == PlanStage.Uncertain && session.Proposal == null && session.SavedId == 0,
            "storage failure cannot report a successful save");
        command.CommandText = "DROP TRIGGER reject";
        command.ExecuteNonQuery();
        // A failed acknowledgement is ambiguous. Even after the fault clears,
        // neither a delayed click nor a new event should retry this creation.
        await session.ConfirmAsync(token);
        await session.ReloadAsync(session.Token);
        session.Back(session.Token);
        await session.ConfirmAsync(session.Token);
        Check(session.Stage == PlanStage.Uncertain && session.SavedId == 0, "uncertain creation was reopened");
        Read(observer, before);
    }
}
