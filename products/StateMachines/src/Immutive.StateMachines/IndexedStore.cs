using System.Security.Cryptography;

namespace Immutive.StateMachines.Recovery;

// One writer owns both files through dispatch. Each save commits the local head and
// its external freshness record together. A closed receipt is inserted in that same
// transaction. No provisional receipt can be mistaken for a completed operation.
internal sealed class IndexedStore<S, I, E> : IDisposable where S : notnull where I : notnull where E : notnull
{
    internal sealed record Head(string Model, string Resource, S Initial, Guid Stamp, long Version,
        S State, JournalEntry<S, I, E>? Pending);
    private static readonly string Model = $"Immutive/1|{typeof(S).AssemblyQualifiedName}|{typeof(I).AssemblyQualifiedName}|{typeof(E).AssemblyQualifiedName}";

    private readonly IndexedPair owner;
    private readonly long slot;
    private readonly string? prefix;
    private Sqlite db => owner.Db;
    private string Id(string id) => prefix is null ? id : prefix + id;
    private Head head;
    private byte[] seal;

    internal string Resource => head.Resource;
    internal JournalEntry<S, I, E>? Pending => head.Pending;
    internal ResourceSnapshot<S> Current => new(head.Version, head.State, head.Pending?.Key.RequestId);

    // Logical rows and VM counters for the statements fetching the application data.
    internal long ReadRows { get; private set; }
    internal long ReadBytes { get; private set; }
    internal long Scans { get; private set; }
    internal long Steps { get; private set; }

    internal static IndexedStore<S, I, E> Create(string path, string witnessPath, string resourceId, S initial) =>
        Single(path, witnessPath, resourceId, initial, true);

    internal static IndexedStore<S, I, E> Open(string path, string witnessPath, string resourceId, S initial) =>
        Single(path, witnessPath, resourceId, initial, false);

    private static IndexedStore<S, I, E> Single(string path, string witnessPath, string resource, S initial, bool create)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(resource);
        ArgumentNullException.ThrowIfNull(initial);
        var start = Start(resource, initial, false);
        var owner = new IndexedPair(path, witnessPath, create);
        try
        {
            if (create) owner.BeginCreation();
            var store = new IndexedStore<S, I, E>(owner, 1, start, create, false);
            if (create) owner.Db.Exec("COMMIT");
            return store;
        }
        catch
        {
            owner.Dispose();
            throw;
        }
    }

    internal static (Head Value, byte[] Body) Start(string resource, S initial, bool grouped)
    {
        var head = new Head(grouped ? "group/" + Model : Model, resource, initial, Guid.NewGuid(), 0, initial, null);
        return (head, Frames.Encode(head));
    }

    // Slots are assigned by ordinal resource ID, independent of caller enumeration order.
    // The model tag prevents a group from ever being opened as a single resource.
    internal IndexedStore(IndexedPair owner, long slot, (Head Value, byte[] Body) start, bool create, bool grouped)
    {
        this.owner = owner;
        this.slot = slot;
        prefix = grouped ? slot.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" : null;
        head = start.Value;
        seal = SHA256.HashData(start.Body);
        if (create) Initialize(start.Body);
        else Load(head);
    }

    private void Initialize(byte[] data)
    {
        using (var local = db.Prepare("INSERT INTO main.live VALUES(?3,?1,?2)"))
        {
            local.Bind(1, seal);
            local.Bind(2, data);
            local.Bind(3, slot);
            local.Step();
        }
        using (var guard = db.Prepare("INSERT INTO guard.latest VALUES(?2,?1)"))
        {
            guard.Bind(1, seal);
            guard.Bind(2, slot);
            guard.Step();
        }
    }

    private void Load(Head expected)
    {
        string resource = expected.Resource;
        S initial = expected.Initial;
        using var read = db.Prepare("""
            SELECT m.seal, m.body, w.seal FROM main.live m, guard.latest w WHERE m.k=?1 AND w.k=?1
            """);
        read.Bind(1, slot);
        if (!read.Step()) throw new InvalidDataException("Missing journal head or witness.");
        seal = read.Blob(0);
        var data = read.Blob(1);
        var witness = read.Blob(2);
        Count(read, 2, seal.Length + data.Length + witness.Length);
        if (!seal.AsSpan().SequenceEqual(witness) || !seal.AsSpan().SequenceEqual(SHA256.HashData(data)))
            throw new InvalidDataException("Journal head differs from the protected witness. Stop and reconcile.");
        head = Frames.Decode<Head>(data);
        if (head.Resource != resource || head.Model != expected.Model || head.Stamp == Guid.Empty ||
            !EqualityComparer<S>.Default.Equals(initial, head.Initial) || head.State is null || head.Version < 0 ||
            (head.Version == 0 && !EqualityComparer<S>.Default.Equals(initial, head.State)))
            throw new InvalidDataException("Wrong model, resource, initial state or version.");
        if (head.Pending is { } plan)
        {
            CheckPlan(plan);
            if (plan.Status is not (ExecutionStatus.Uncertain or ExecutionStatus.NeedsReview) ||
                plan.Evidence != null || plan.Version != head.Version ||
                !EqualityComparer<S>.Default.Equals(head.State, plan.Before))
                throw new InvalidDataException("Invalid outstanding plan.");
        }
    }

    private void Count(Sqlite.Statement read, int rows, int bytes)
    {
        ReadRows += rows;
        ReadBytes += bytes;
        Scans += read.FullScans;
        Steps += read.VmSteps;
    }

    private void CheckPlan(in JournalEntry<S, I, E> row)
    {
        if (row.Key.ResourceId != Resource || string.IsNullOrWhiteSpace(row.Key.RequestId) ||
            string.IsNullOrWhiteSpace(row.Definition) || row.Version < 0 || row.Version == long.MaxValue ||
            row.Before is null || row.Input is null || row.After is null || row.Effect is null)
            throw new InvalidDataException("Malformed plan.");
        row.Assumptions.Validate(row.Guarantee);
        row.Receiver.Validate();
    }

    internal JournalEntry<S, I, E>? Find(string id)
    {
        owner.Check();
        using var read = db.Prepare("SELECT body,checksum FROM main.receipts WHERE id=?1");
        read.Bind(1, Id(id));
        if (!read.Step())
        {
            Count(read, 0, 0);
            return null;
        }
        var data = read.Blob(0);
        var checksum = read.Blob(1);
        Count(read, 1, data.Length + checksum.Length);
        if (!checksum.AsSpan().SequenceEqual(SHA256.HashData(data)))
            throw new InvalidDataException("Receipt checksum failed.");
        var row = Frames.Decode<JournalEntry<S, I, E>>(data);
        CheckPlan(row);
        if (row.Key.RequestId != id || row.Version >= head.Version ||
            !IsTerminal(row)) throw new InvalidDataException("Receipt does not match request or version.");
        return row;
    }

    private static bool IsTerminal(in JournalEntry<S, I, E> row) => row.Evidence is { } proof
        ? proof.IsValid && proof.Key == row.Key && proof.Version == row.Version && proof.Status == row.Status
        : row.Status == ExecutionStatus.Completed;

    internal readonly record struct Write(IndexedStore<S, I, E> Store, JournalEntry<S, I, E> Row);

    private readonly record struct Change(IndexedStore<S, I, E> Store, Head Value, byte[] Seal)
    {
        internal void Publish()
        {
            Store.head = Value;
            Store.seal = Seal;
        }
    }

    internal void Save(in JournalEntry<S, I, E> row)
    {
        owner.Check();
        bool intent = row.Status == ExecutionStatus.Uncertain;
        bool review = row.Status == ExecutionStatus.NeedsReview;
        try
        {
            if (intent) IndexedFaults.OnPhase?.Invoke("before-intent");
            db.Exec("BEGIN IMMEDIATE");
            var change = Stage(row);
            IndexedFaults.OnPhase?.Invoke(intent ? "intent-ready" : review ? "review-ready" : "final-ready");
            db.Exec("COMMIT");
            IndexedFaults.OnPhase?.Invoke(intent ? "intent-committed" : review ? "review-committed" : "final-committed");
            change.Publish();
        }
        catch
        {
            owner.Fail();
            throw;
        }
    }

    internal static void Commit(IndexedPair owner, List<Write> writes, bool intent)
    {
        if (writes.Count == 0) return;
        var changes = new Change[writes.Count];
        lock (owner.Gate)
        {
            owner.Check();
            try
            {
                owner.Db.Exec("BEGIN IMMEDIATE");
                for (int i = 0; i < writes.Count; i++)
                {
                    var item = writes[i];
                    if (item.Store.owner != owner ||
                        item.Row.Status != (intent ? ExecutionStatus.Uncertain : ExecutionStatus.Completed))
                        throw new InvalidOperationException("Unrelated write in phase.");
                    changes[i] = item.Store.Stage(item.Row);
                }
                IndexedFaults.OnPhase?.Invoke(intent ? "batch-intent-ready" : "batch-final-ready");
                owner.Db.Exec("COMMIT");
                IndexedFaults.OnPhase?.Invoke(intent ? "batch-intent-committed" : "batch-final-committed");
                foreach (var change in changes) change.Publish();
            }
            catch
            {
                // COMMIT may have reached disk. No publication, dispatch or further work until reopen.
                owner.Fail();
                throw;
            }
        }
    }

    private Change Stage(in JournalEntry<S, I, E> row)
    {
        CheckPlan(row);
        bool intent = row.Status == ExecutionStatus.Uncertain;
        bool review = row.Status == ExecutionStatus.NeedsReview;
        bool final = !intent && !review;
        if (row.Version != head.Version || !EqualityComparer<S>.Default.Equals(head.State, row.Before))
            throw new InvalidDataException("Stale source.");
        if (head.Pending is { } plan)
        {
            if (plan with { Status = row.Status, Evidence = row.Evidence } != row ||
                (plan.Status == ExecutionStatus.NeedsReview) != (row.Evidence != null) ||
                !(IsTerminal(row) || (review && row.Evidence == null)))
                throw new InvalidDataException("Invalid continuation.");
        }
        else if (!intent || row.Evidence != null)
            throw new InvalidDataException("Missing matching intent.");

        var next = head with
        {
            Stamp = Guid.NewGuid(),
            Version = final ? head.Version + 1 : head.Version,
            State = row.Status == ExecutionStatus.Completed ? row.After : row.Before,
            Pending = final ? null : row
        };
        byte[] body = Frames.Encode(next);
        Frames.CheckResolutionSize(row, body.Length);
        byte[] token = SHA256.HashData(body);
        if (final)
        {
            byte[] receipt = Frames.Encode(row);
            using var insert = db.Prepare("INSERT INTO main.receipts VALUES(?1,?2,?3)");
            insert.Bind(1, Id(row.Key.RequestId));
            insert.Bind(2, receipt);
            insert.Bind(3, SHA256.HashData(receipt));
            insert.Step();
            IndexedFaults.OnPhase?.Invoke("receipt-staged");
        }
        // Recheck ID absence inside the admission transaction, before any effect.
        string sql = "UPDATE main.live SET seal=?1,body=?2 WHERE k=?4 AND seal=?3";
        if (intent) sql += " AND NOT EXISTS(SELECT 1 FROM main.receipts WHERE id=?5)";
        using (var change = db.Prepare(sql))
        {
            change.Bind(1, token);
            change.Bind(2, body);
            change.Bind(3, seal);
            change.Bind(4, slot);
            if (intent) change.Bind(5, Id(row.Key.RequestId));
            change.Step();
            RequireChange();
            IndexedFaults.OnPhase?.Invoke("head-changed");
        }
        using (var advance = db.Prepare("UPDATE guard.latest SET seal=?1 WHERE k=?3 AND seal=?2"))
        {
            advance.Bind(1, token);
            advance.Bind(2, seal);
            advance.Bind(3, slot);
            advance.Step();
            RequireChange();
            IndexedFaults.OnPhase?.Invoke("witness-changed");
        }
        return new(this, next, token);
    }

    private void RequireChange()
    {
        if (db.Changes != 1) throw new InvalidDataException("Head, witness or request ID changed.");
    }

    public void Dispose() => owner.Dispose();
}
