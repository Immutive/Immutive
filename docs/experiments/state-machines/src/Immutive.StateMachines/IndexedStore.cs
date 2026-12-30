using System.Security.Cryptography;

namespace Immutive.StateMachines;

// One writer owns both files through dispatch. Each save commits the local head and
// its external freshness record together. A closed receipt is inserted in that same
// transaction. No provisional receipt can be mistaken for a completed operation.
internal sealed class IndexedStore<S, I, E> : IDisposable where S : notnull where I : notnull where E : notnull
{
    internal sealed record Head(string Model, string Resource, S Initial, Guid Stamp, long Version,
        S State, JournalEntry<S, I, E>? Pending);
    private static readonly string Model = $"Immutive/1|{typeof(S).AssemblyQualifiedName}|{typeof(I).AssemblyQualifiedName}|{typeof(E).AssemblyQualifiedName}";

    private readonly FileStream dataLock;
    private readonly FileStream witnessLock;
    private readonly Sqlite db;
    private Head head;
    private byte[] seal;
    private bool poisoned;

    internal string Resource => head.Resource;
    internal JournalEntry<S, I, E>? Pending => head.Pending;
    internal ResourceSnapshot<S> Current => new(head.Version, head.State, head.Pending?.Key.RequestId);

    // Logical rows and VM counters for the statements fetching the application data.
    internal long ReadRows { get; private set; }
    internal long ReadBytes { get; private set; }
    internal long Scans { get; private set; }
    internal long Steps { get; private set; }

    internal static IndexedStore<S, I, E> Create(string path, string witnessPath, string resourceId, S initial) =>
        new(path, witnessPath, resourceId, initial, create: true);

    internal static IndexedStore<S, I, E> Open(string path, string witnessPath, string resourceId, S initial) =>
        new(path, witnessPath, resourceId, initial, create: false);

    private IndexedStore(string path, string witnessPath, string resource, S initial, bool create)
    {
        if (!OperatingSystem.IsLinux()) throw new PlatformNotSupportedException("Linux SQLite spike.");
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentException.ThrowIfNullOrWhiteSpace(witnessPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(resource);
        ArgumentNullException.ThrowIfNull(initial);
        path = Path.GetFullPath(path);
        witnessPath = Path.GetFullPath(witnessPath);
        if (path == witnessPath || Reserved(path) || Reserved(witnessPath))
            throw new ArgumentException("Use distinct SQLite paths without reserved sidecar suffixes.");

        head = new(Model, resource, initial, Guid.NewGuid(), 0, initial, null);
        var initialData = Frames.Encode(head);
        seal = SHA256.HashData(initialData);
        dataLock = Own(path);
        try
        {
            witnessLock = Own(witnessPath);
            if (create)
            {
                if (File.Exists(path) || File.Exists(witnessPath))
                    throw new IOException("Refusing to replace an existing journal or witness.");
                NewFile(path);
                NewFile(witnessPath);
            }
            else if (!File.Exists(path) || !File.Exists(witnessPath))
                throw new FileNotFoundException("The authoritative journal and its witness are both required.");

            db = new Sqlite(path);
            using (var attach = db.Prepare("ATTACH DATABASE ?1 AS guard"))
            {
                attach.Bind(1, witnessPath);
                attach.Step();
            }
            // WAL and in-memory journals do not support cross-file atomicity.
            Configure("main");
            Configure("guard");
            if (create) Initialize(initialData);
            else Load(resource, initial);
        }
        catch
        {
            db?.Dispose();
            witnessLock?.Dispose();
            dataLock.Dispose();
            throw;
        }
    }

    private static bool Reserved(string path) =>
        path.EndsWith(".owner", StringComparison.Ordinal) || path.EndsWith("-journal", StringComparison.Ordinal) ||
        path.EndsWith("-wal", StringComparison.Ordinal) || path.EndsWith("-shm", StringComparison.Ordinal);

    // Stable, distinct, private paths with no hard-link aliases are part of the storage
    // contract. The explicit lease remains active even when .NET implicit locking is off.
    private static FileStream Own(string path)
    {
        string owner = path + ".owner";
        if (new FileInfo(path).LinkTarget != null || new FileInfo(owner).LinkTarget != null)
            throw new IOException("Use the original journal, witness and owner paths.");
        var lease = new FileStream(owner, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        const int exclusive = 2, noWait = 4;
        if (JournalLease.LockFile(lease.SafeFileHandle, exclusive | noWait) == 0) return lease;
        lease.Dispose();
        throw new IOException("Cannot exclusively own the journal and witness.");
    }

    [System.Runtime.Versioning.SupportedOSPlatform("linux")]
    private static void NewFile(string path)
    {
        using var file = new FileStream(path, new FileStreamOptions
        {
            Mode = FileMode.CreateNew, Access = FileAccess.ReadWrite, Share = FileShare.None,
            UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite
        });
    }

    private void Configure(string schema)
    {
        using (var mode = db.Prepare($"PRAGMA {schema}.journal_mode"))
            if (!mode.Step() || mode.Text(0) != "delete")
                throw new InvalidDataException("Both files must use SQLite DELETE rollback journals.");
        db.Exec($"PRAGMA {schema}.synchronous=FULL");
        using var sync = db.Prepare($"PRAGMA {schema}.synchronous");
        if (!sync.Step() || sync.Long(0) < 2) throw new IOException("SQLite FULL synchronization unavailable.");
    }

    private void Initialize(byte[] data)
    {
        db.Exec("""
            BEGIN IMMEDIATE;
            CREATE TABLE main.live(k INTEGER PRIMARY KEY CHECK(k=1), seal BLOB NOT NULL, body BLOB NOT NULL);
            CREATE TABLE main.receipts(id TEXT PRIMARY KEY, body BLOB NOT NULL, checksum BLOB NOT NULL);
            CREATE TRIGGER prevent_delete BEFORE DELETE ON receipts
                BEGIN SELECT RAISE(ABORT,'Closed receipts are immutable'); END;
            CREATE TRIGGER prevent_update BEFORE UPDATE ON receipts
                BEGIN SELECT RAISE(ABORT,'Closed receipts are immutable'); END;
            CREATE TABLE guard.latest(k INTEGER PRIMARY KEY CHECK(k=1), seal BLOB NOT NULL);
            """);
        using (var local = db.Prepare("INSERT INTO main.live VALUES(1,?1,?2)"))
        {
            local.Bind(1, seal);
            local.Bind(2, data);
            local.Step();
        }
        using (var guard = db.Prepare("INSERT INTO guard.latest VALUES(1,?1)"))
        {
            guard.Bind(1, seal);
            guard.Step();
        }
        db.Exec("COMMIT");
    }

    private void Load(string resource, S initial)
    {
        using var read = db.Prepare("""
            SELECT m.seal, m.body, w.seal FROM main.live m, guard.latest w WHERE m.k=1 AND w.k=1
            """);
        if (!read.Step()) throw new InvalidDataException("Missing journal head or witness.");
        seal = read.Blob(0);
        var data = read.Blob(1);
        var witness = read.Blob(2);
        Count(read, 2, seal.Length + data.Length + witness.Length);
        if (!seal.AsSpan().SequenceEqual(witness) || !seal.AsSpan().SequenceEqual(SHA256.HashData(data)))
            throw new InvalidDataException("Journal head differs from the protected witness. Stop and reconcile.");
        head = Frames.Decode<Head>(data);
        if (head.Resource != resource || head.Model != Model || head.Stamp == Guid.Empty ||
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
        if (poisoned) throw new InvalidOperationException("Reopen after failed persistence.");
        using var read = db.Prepare("SELECT body,checksum FROM main.receipts WHERE id=?1");
        read.Bind(1, id);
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

    internal void Save(in JournalEntry<S, I, E> row)
    {
        if (poisoned) throw new InvalidOperationException("Reopen after failed persistence.");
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
        byte[] token = SHA256.HashData(body);
        try
        {
            if (intent) IndexedFaults.OnPhase?.Invoke("before-intent");
            db.Exec("BEGIN IMMEDIATE");
            if (final)
            {
                byte[] receipt = Frames.Encode(row);
                using var insert = db.Prepare("INSERT INTO main.receipts VALUES(?1,?2,?3)");
                insert.Bind(1, row.Key.RequestId);
                insert.Bind(2, receipt);
                insert.Bind(3, SHA256.HashData(receipt));
                insert.Step();
                IndexedFaults.OnPhase?.Invoke("receipt-staged");
            }
            // Recheck ID absence inside the admission transaction, before any effect.
            string sql = "UPDATE main.live SET seal=?1,body=?2 WHERE k=1 AND seal=?3";
            if (intent) sql += " AND NOT EXISTS(SELECT 1 FROM main.receipts WHERE id=?4)";
            using (var change = db.Prepare(sql))
            {
                change.Bind(1, token);
                change.Bind(2, body);
                change.Bind(3, seal);
                if (intent) change.Bind(4, row.Key.RequestId);
                change.Step();
                RequireChange();
                IndexedFaults.OnPhase?.Invoke("head-changed");
            }
            using (var advance = db.Prepare("UPDATE guard.latest SET seal=?1 WHERE k=1 AND seal=?2"))
            {
                advance.Bind(1, token);
                advance.Bind(2, seal);
                advance.Step();
                RequireChange();
                IndexedFaults.OnPhase?.Invoke("witness-changed");
            }
            IndexedFaults.OnPhase?.Invoke(intent ? "intent-ready" : review ? "review-ready" : "final-ready");
            db.Exec("COMMIT");
            IndexedFaults.OnPhase?.Invoke(intent ? "intent-committed" : review ? "review-committed" : "final-committed");
            head = next;
            seal = token;
        }
        catch
        {
            // Dispose closes the connection and rolls back an uncommitted transaction.
            // Never guess whether a failed COMMIT actually reached storage.
            poisoned = true;
            throw;
        }
    }

    private void RequireChange()
    {
        if (db.Changes != 1) throw new InvalidDataException("Head, witness or request ID changed.");
    }

    public void Dispose()
    {
        try { db.Dispose(); }
        finally
        {
            witnessLock.Dispose();
            dataLock.Dispose();
        }
    }
}

internal static class JournalLease
{
    [System.Runtime.InteropServices.DllImport("libc", EntryPoint = "flock", SetLastError = true)]
    internal static extern int LockFile(Microsoft.Win32.SafeHandles.SafeFileHandle file, int operation);
}
