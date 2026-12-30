using BusinessDataManagement;
using Microsoft.Data.Sqlite;
using static Test;

internal static class Orders
{
    const int Sku = 52; // Seeded by Store with stock 5.
    static Draft For(int n) => new("West", [new(1, Sku, n)]);
    static int Units(Book book, long key) => book.Orders[key].Lines.Single().Quantity;

    // Precondition: A and B are the only orders. Never use this fixture as a general stock check.
    static bool Snapshot(Book book, int a, int b) =>
        book.Orders.Count == 2 && Units(book, 1) == a && Units(book, 2) == b &&
        book.Reserved.Count == 1 && book.Reserved[Sku] == a + b && a + b <= 5;

    enum Outcome { Rejected, Conflict, NoChange, Write }
    readonly record struct Observation(Outcome Outcome, int A, int B, int Held, string? Error);

    // Independent expectation from units in orders, without Book.Without, Add or generated rules.
    static Outcome Oracle(int a, int b, int otherNow, int ask)
    {
        if (ask < 1 || ask > 5 - b) return Outcome.Rejected;
        if (otherNow != b) return Outcome.Conflict;
        return ask == a ? Outcome.NoChange : Outcome.Write;
    }

    static void Finite(Store store)
    {
        var products = store.Catalog;
        void Reset(int a, int b)
        {
            var owner = new Ledger(store);
            Expect(owner.Save(1, For(1)) == null && owner.Save(2, For(b)) == null &&
                   owner.Save(1, For(a)) == null && Snapshot(owner.Current, a, b), "fixture");
        }
        int total = 0, accepted = 0, noRollback = 0, stale = 0, unsafeStock = 0;
        for (int a = 1; a <= 4; a++)
        for (int b = 1; b <= 5 - a; b++)
        {
            for (int otherNow = 1; otherNow <= 5 - a; otherNow++)
            for (int ask = 0; ask <= 6; ask++)
            {
                Reset(a, b);
                var client = new Ledger(store);
                var original = client.Current;
                long before = client.Version;
                var draft = For(ask);
                var error = original.WithOrder(products, 1, draft, out var next);
                bool valid = error == null;
                var writer = new Ledger(store);
                Expect(writer.Save(2, For(otherNow)) == null, "intervening operation");
                var reply = client.Save(1, draft);
                var observed = reply != null ? client.Conflict ? Outcome.Conflict : Outcome.Rejected :
                    client.Version == before ? Outcome.NoChange : Outcome.Write;
                var expected = Oracle(a, b, otherNow, ask);
                var (disk, revision) = store.Read(out _, force: true);
                Expect(observed == expected && valid == (expected != Outcome.Rejected) &&
                       Snapshot(original, a, b) &&
                       (valid ? Snapshot(next, ask, b) : ReferenceEquals(next, original)) &&
                       (expected == Outcome.Write ? Snapshot(client.Current, ask, b) :
                           ReferenceEquals(client.Current, original)) &&
                       Snapshot(disk, expected == Outcome.Write ? ask : a, otherNow) &&
                       revision == before + (otherNow == b ? 0 : 1) + (expected == Outcome.Write ? 1 : 0),
                    $"A{a} B{b} -> B{otherNow} A{ask} expected {expected}, observed {observed}");
                total++;
                if (valid) accepted++;
                var badError = original.Without(1).Add(products, 1, draft, out var intermediate);
                if (badError != null && !intermediate.Orders.ContainsKey(1)) noRollback++;
                if (valid && b != otherNow)
                {
                    stale++;
                    if (ask + otherNow > 5) unsafeStock++;
                }
            }
        }
        Reset(2, 2);
        Expect(total == 210 && accepted > 0 && noRollback > 0 && stale > 0 && unsafeStock > 0, "negative controls");
        Console.WriteLine($"Orders: {total} cases, {accepted} valid proposals, mismatches=0; " +
            $"no rollback loses A={noRollback}, no revision check admits stale={stale}, oversells={unsafeStock}.");
    }

    static void Execute(string path, string sql)
    {
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder
            { DataSource = path, Pooling = false }.ToString());
        db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    internal static async Task Check()
    {
        string path = Path.Combine(Path.GetTempPath(), $"composition-{Guid.NewGuid():N}.db");
        try
        {
            var store = new Store(path);
            var products = store.Catalog;
            Expect(products.Get(Sku)?.OnHand == 5, "fixture stock");
            var client = new Ledger(store);
            Expect(client.Save(0, For(3)) == null && client.Save(0, For(2)) == null, "seed orders");
            var original = client.Current;
            Expect(client.Save(1, For(3)) == null && client.Version == 2 && Snapshot(original, 3, 2), "no-op");

            // Recoverable draft. Keep the exact same edit session across both failures.
            var edit = Draft.StructureSchema.BeginEdit(original.Orders[1].Edit());
            edit.EnableHistory(4);
            edit.Fields.Lines.ByKey(1).Quantity.Set(4);
            int calls = 0;
            string? error = null;
            Task<Draft?> Publish(Draft input, CancellationToken token)
            {
                calls++;
                error = client.Save(1, input);
                return Task.FromResult(error == null ? input : null);
            }
            Expect(!await edit.CommitAsync(Publish) && calls == 1 && !client.Conflict &&
                   ReferenceEquals(client.Current, original) && edit.CanUndo && edit.HasChanges &&
                   Snapshot(store.Read(out _, force: true).Item1, 3, 2), "reject privately");
            Expect(original.Without(1).Add(products, 1, For(4), out var broken) != null &&
                   !broken.Orders.ContainsKey(1) && broken.Reserved[Sku] == 2, "rollback mutant");
            var writer = new Ledger(new Store(path));
            Expect(writer.Save(2, For(1)) == null && client.Save(1, For(3)) != null &&
                   client.Conflict && client.Version == 2 && client.Reload(1) == null &&
                   client.Version == 3 && Snapshot(client.Current, 3, 1), "stale no-op conflict");
            edit.Refresh();
            Expect(edit.CanUndo && edit.HasChanges && !client.CanUndo, "only draft history remains");

            // Lose the insert after the revision update. The winner then consumes the newly freed unit.
            Execute(path, "CREATE TRIGGER stop BEFORE INSERT ON orders BEGIN SELECT RAISE(ABORT,'test'); END");
            Expect(!await edit.CommitAsync(Publish) && calls == 2 && error != null &&
                   client.Version == 3 && !client.Conflict && edit.CanUndo && edit.HasChanges &&
                   Snapshot(store.Read(out _, force: true).Item1, 3, 1), "rollback and keep draft");
            Execute(path, "DROP TRIGGER stop");
            Expect(client.Current.WithOrder(products, 1, For(4), out var validAt3) == null, "old proposal");
            var stalePlan = Pending.Create(store, For(4));
            Expect(writer.Save(2, For(2)) == null && !await edit.CommitAsync(Publish) && calls == 3 &&
                   !stalePlan.Apply() && client.Conflict && client.Version == 3 && edit.CanUndo && edit.HasChanges &&
                   client.Reload(1) == null && client.Version == 4 && Snapshot(client.Current, 3, 2),
                "optimistic retry must not publish an obsolete allocation");
            edit.Refresh();
            Expect(!await edit.CommitAsync(Publish) && calls == 4 && !client.Conflict && edit.CanUndo &&
                   Snapshot(client.Current, 3, 2), "reject after rechecking stock");
            edit.Fields.Lines.ByKey(1).Quantity.Set(2);
            Expect(await edit.CommitAsync(Publish) && calls == 5 && !edit.CanUndo && !edit.HasChanges &&
                   client.Version == 5 && Snapshot(client.Current, 2, 2), "correct and commit once");
            var reopened = new Ledger(new Store(path));
            Expect(reopened.Version == 5 && Snapshot(reopened.Current, 2, 2), "on disk");
            Console.WriteLine("SQLite: (3,2) -> reject A4 -> B1 -> stale no-op -> reload -> ABORT -> B2 -> " +
                "conflict -> reload -> reject A4 -> correct A2 -> reopen (2,2) v5. Draft commits attempted=5.");

            ComparePlans(products, original);
            CompareWrites(store, validAt3, stalePlan);
            Finite(store);

            // Mutation on the disposable DB only: tag an old proposal with a *new* version.
            var latest = new Ledger(store);
            Expect(Snapshot(latest.Current, 2, 2), "benchmark restored orders");
            Expect(!store.Write(3, 1, validAt3) && store.Write(latest.Version, 1, validAt3),
                "mutation: decouple proposal from its source revision");
            Expect(Snapshot(store.Initial().Item1, 4, 1), "misleading warm cache");
            try { store.Read(out _, force: true); }
            catch (InvalidDataException e) when (e.Message == "Invalid stored order 2.")
            {
                Console.WriteLine("Mutant: fresh version + stale proposal passes CAS. Warm cache A4/B1, " +
                    "disk A4/B2 (6 > 5), independent read rejects order 2.");
                return;
            }
            throw new InvalidOperationException("expected oversold persisted order");
        }
        finally { File.Delete(path); }
    }

    static void ComparePlans(Catalog products, Book original)
    {
        foreach (var ask in new[] { 2, 4 })
        {
            Draft draft = For(ask);
            Observation Run(bool composed)
            {
                Book next;
                string? error;
                if (composed) error = original.WithOrder(products, 1, draft, out next);
                else
                {
                    error = original.Without(1).Add(products, 1, draft, out next);
                    if (error != null) next = original;
                }
                return new(error == null ? Outcome.Write : Outcome.Rejected,
                    next.Orders[1].Lines[0].Quantity, next.Orders[2].Lines[0].Quantity, next.Reserved[Sku], error);
            }
            Expect(Run(false) == Run(true), "manual proposal");
            Compare($"plan-A{ask}", 10_000, () => Run(false), () => Run(true));
        }
    }

    // No public constructor or way to borrow a new version for an existing proposal.
    sealed class Pending
    {
        readonly Store store;
        readonly long version;
        readonly Book candidate;

        Pending(Store store, long version, Book candidate) =>
            (this.store, this.version, this.candidate) = (store, version, candidate);

        // Timed fixture only: an existing A, changed quantity and a valid allocation.
        internal static Pending Create(Store store, Draft draft)
        {
            var (book, version) = store.Initial();
            Expect(book.WithOrder(store.Catalog, 1, draft, out var next) == null, "invalid plan");
            return new(store, version, next);
        }

        internal bool Apply() => store.Write(version, 1, candidate);
    }

    static void CompareWrites(Store store, Book validAt3, Pending stalePlan)
    {
        var two = For(2);
        var three = For(3);
        int index = 0;
        bool Run(bool composed)
        {
            var draft = index++ % 2 == 0 ? three : two;
            if (composed) return Pending.Create(store, draft).Apply();
            var (book, version) = store.Initial();
            Expect(book.WithOrder(store.Catalog, 1, draft, out var next) == null, "invalid plan");
            return store.Write(version, 1, next);
        }
        var before = store.Initial().Item2;
        Compare("sqlite-write", 20, () => Run(false), () => Run(true));
        Expect(store.Initial().Item2 == before + index && Snapshot(store.Read(out _, force: true).Item1, 2, 2),
            "all writes published");
        Compare("sqlite-stale", 20, () => store.Write(3, 1, validAt3), stalePlan.Apply);
        Expect(store.Initial().Item2 == before + index, "all stale writes blocked");
        Compare("sqlite-recovery", 20, () => !store.Write(3, 1, validAt3) && Run(false),
            () => !stalePlan.Apply() && Run(true));
        Expect(store.Initial().Item2 == before + index && Snapshot(store.Read(out _, force: true).Item1, 2, 2),
            "all corrected writes published");
    }
}
