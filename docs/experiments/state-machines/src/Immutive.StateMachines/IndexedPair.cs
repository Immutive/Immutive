namespace Immutive.StateMachines;

// The same connection owns both rollback journals. A group has one exclusive
// writer, including when an individual operation suspends across an await.
internal sealed class IndexedPair : IDisposable
{
    private readonly FileStream dataLock;
    private readonly FileStream witnessLock;
    private readonly Sqlite db;
    private int active;
    private volatile bool failed;

    internal Sqlite Db => db;
    internal Lock Gate { get; } = new();

    internal void Check()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref active) == -1, this);
        if (failed) throw new InvalidOperationException("Ambiguous group write. Dispose and reopen both files.");
    }

    internal bool Enter()
    {
        int previous = Interlocked.CompareExchange(ref active, 1, 0);
        ObjectDisposedException.ThrowIf(previous == -1, this);
        if (previous != 0) return false;
        if (!failed) return true;
        Exit();
        throw new InvalidOperationException("Ambiguous group write. Dispose and reopen both files.");
    }

    internal void Exit() => Volatile.Write(ref active, 0);
    internal void Fail() => failed = true;

    internal IndexedPair(string path, string witnessPath, bool create)
    {
        if (!OperatingSystem.IsLinux()) throw new PlatformNotSupportedException("Linux SQLite spike.");
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentException.ThrowIfNullOrWhiteSpace(witnessPath);
        path = Path.GetFullPath(path);
        witnessPath = Path.GetFullPath(witnessPath);
        if (path == witnessPath || Reserved(path) || Reserved(witnessPath))
            throw new ArgumentException("Use distinct SQLite paths without reserved sidecar suffixes.");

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


    internal void BeginCreation()
    {
        db.Exec("""
            BEGIN IMMEDIATE;
            CREATE TABLE main.live(k INTEGER PRIMARY KEY CHECK(k>0), seal BLOB NOT NULL, body BLOB NOT NULL);
            CREATE TABLE main.receipts(id TEXT PRIMARY KEY, body BLOB NOT NULL, checksum BLOB NOT NULL);
            CREATE TRIGGER prevent_delete BEFORE DELETE ON receipts
                BEGIN SELECT RAISE(ABORT,'Closed receipts are immutable'); END;
            CREATE TRIGGER prevent_update BEFORE UPDATE ON receipts
                BEGIN SELECT RAISE(ABORT,'Closed receipts are immutable'); END;
            CREATE TABLE guard.latest(k INTEGER PRIMARY KEY CHECK(k>0), seal BLOB NOT NULL);
            """);
    }

    internal void RequireSize(int expected)
    {
        using var query = db.Prepare("SELECT (SELECT COUNT(*) FROM main.live), (SELECT COUNT(*) FROM guard.latest)");
        if (!query.Step() || query.Long(0) != expected || query.Long(1) != expected)
            throw new InvalidDataException("Open the complete original set of resources.");
    }

    public void Dispose()
    {
        int previous = Interlocked.CompareExchange(ref active, -1, 0);
        if (previous == 1) throw new InvalidOperationException("Wait for the active group operation.");
        if (previous != 0) return;
        lock (Gate)
        {
            try { db.Dispose(); }
            finally
            {
                witnessLock.Dispose();
                dataLock.Dispose();
            }
        }
    }
}

internal static class JournalLease
{
    [System.Runtime.InteropServices.DllImport("libc", EntryPoint = "flock", SetLastError = true)]
    internal static extern int LockFile(Microsoft.Win32.SafeHandles.SafeFileHandle file, int operation);
}
