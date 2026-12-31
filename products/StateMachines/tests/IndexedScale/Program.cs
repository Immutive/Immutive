using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using Immutive.StateMachines;
using Immutive.StateMachines.Recovery;
using Entry = Immutive.StateMachines.Recovery.JournalEntry<int, int, int>;
using Journal = Immutive.StateMachines.Recovery.OperationJournal<int, int, int>;
using Store = Immutive.StateMachines.Recovery.IndexedStore<int, int, int>;
using static Immutive.StateMachines.Recovery.ExecutionStatus;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
if (args.Length != 3) throw new ArgumentException("seed|probe|finish directory positive-count");
int size = int.Parse(args[2]);
if (size is < 3 or > 100_000_000) throw new ArgumentOutOfRangeException(nameof(size));
var folder = Path.GetFullPath(args[1]);
var operation = new Operation<int, int, int>(
    new(0, (s, delta) => Decision.Accept(s + delta, delta), s => s >= 0),
    "count/v1", new(TimeSpan.Zero, null, false), Guarantee.AtMostOnce);
var receiver = new Receiver();

switch (args[0])
{
    case "seed":
        var started = Stopwatch.StartNew();
        Seed(folder, size);
        Console.Error.WriteLine($"SQLite {Sqlite.Version}, seeded {size} pairs in {started.Elapsed.TotalSeconds:F3} s");
        break;
    case "probe":
        Console.WriteLine("ids,mode,trial,open_us,managed_alloc_B,estimated_live_B,storage_B,open_rows,open_bytes,scan_steps,vm_steps,three_receipts_us");
        Measure(folder, size, true, 0);
        var warm = Directory.CreateTempSubdirectory();
        try
        {
            Seed(warm.FullName, 4);
            Measure(warm.FullName, 4, true, -1);
            Measure(warm.FullName, 4, false, -1);
        }
        finally { warm.Delete(true); }
        for (int trial = 1; trial <= 7; trial++) Measure(folder, size, true, trial);
        Measure(folder, size, false, 1);
        break;
    case "finish":
        foreach (bool indexed in new[] { true, false })
        {
            using var journal = Open(folder, indexed);
            var app = operation.Bind(journal, receiver);
            Check(app.Execute("other", size, 1).Status == Busy);
            Check(app.Resume("lost").Status == NeedsReview);
            Check(app.Resolve(new(new("meter", "lost"), size, Resolution.Applied, "verified/lost")).Status == Completed);
            Check(app.Execute("next", size + 1, 1).Status == Completed);
            Check(app.Resume("0").State == 1 && app.Current.State == size + 2);
        }
        Check(receiver.Calls == 2);
        using (var journal = Open(folder, true))
            Check(journal.Current == new ResourceSnapshot<int>(size + 2, size + 2, null) &&
                journal.FindResolution("lost")?.Outcome == Resolution.Applied);
        Console.Error.WriteLine($"Verified review, next command and historical ID after {size} receipts");
        break;
    default: throw new ArgumentException("Unknown command");
}

static void Check(bool valid)
{
    if (!valid) throw new InvalidOperationException("Scale check failed.");
}

static Journal Open(string root, bool indexed) => indexed
    ? Journal.OpenIndexed(Path.Join(root, "data"), Path.Join(root, "witness"), "meter", 0)
    : Journal.OpenFile(Path.Join(root, "full"), "meter", 0);

void Measure(string root, int n, bool indexed, int trial)
{
    long FileBytes(string name) => new FileInfo(Path.Join(root, name)).Length;
    long storage = indexed ? FileBytes("data") + FileBytes("witness") : FileBytes("full");
    long memory = GC.GetTotalMemory(true);
    long allocated = GC.GetAllocatedBytesForCurrentThread();
    long start = Stopwatch.GetTimestamp();
    using var journal = Open(root, indexed);
    var app = operation.Bind(journal, receiver);
    var snapshot = app.Current;
    var pending = journal.Pending;
    double micros = Stopwatch.GetElapsedTime(start).TotalMicroseconds;
    long delta = GC.GetAllocatedBytesForCurrentThread() - allocated;
    long live = GC.GetTotalMemory(true) - memory;
    Check(snapshot == new ResourceSnapshot<int>(n, n, "lost") && pending?.Status == Uncertain &&
        pending.Value.Before == n && pending.Value.After == n + 1);
    long rows = 2L * n + 2, payload = storage;
    long scans = 0, steps = 0;
    if (indexed)
    {
        var stats = journal.Storage;
        rows = stats.ReadRows;
        payload = stats.ReadBytes;
        scans = stats.Scans;
        steps = stats.Steps;
        Check(rows == 2 && scans == 0 && steps is > 0 and < 100);
    }
    int[] ids = [0, n / 2, n - 1];
    string[] keys = ids.Select(id => id.ToString()).ToArray();
    start = Stopwatch.GetTimestamp();
    for (int i = 0; i < keys.Length; i++)
    {
        var old = app.Resume(keys[i]);
        Check(old.Status == Completed && old.State == ids[i] + 1);
    }
    double reads = Stopwatch.GetElapsedTime(start).TotalMicroseconds;
    Check(receiver.Calls == 0 && app.Current == snapshot && app.Execute("0", 0, 2).Status == Conflict);
    Check(app.Resume("absent").Status == NotFound && app.Execute("other", n, 1).Status == Busy);
    if (indexed) Check(journal.Storage.Scans == 0 && journal.Storage.ReadRows == 6);
    if (trial >= 0)
        Console.WriteLine($"{n},{(trial == 0 ? "indexed-first" : indexed ? "indexed" : "full")},{trial},{micros:F2},{delta},{live},{storage}," +
            $"{rows},{payload},{(indexed ? scans : "")},{(indexed ? steps : "")},{reads:F2}");
}

// Fixture preparation only. Build the *same* JSON records in bulk, flush once at the end.
// No real effects occur here. Ordinary saves and crash tests always use the library's own commits.
void Seed(string root, int n)
{
    string data = Path.Join(root, "data"), witness = Path.Join(root, "witness"), full = Path.Join(root, "full");
    using (Journal.CreateIndexed(data, witness, "meter", 0)) { }
    using (Journal.CreateFile(full, "meter", 0)) { }
    using var log = new FileStream(full, FileMode.Append, FileAccess.Write, FileShare.None, 65536);
    using var db = new Sqlite(data);
    using (var attach = db.Prepare("ATTACH DATABASE ?1 AS guard"))
    {
        attach.Bind(1, witness);
        attach.Step();
    }
    db.Exec("BEGIN IMMEDIATE");
    Store.Head head;
    using (var q = db.Prepare("SELECT body FROM live WHERE k=1"))
    {
        Check(q.Step());
        head = Frames.Decode<Store.Head>(q.Blob(0));
    }
    Entry Plan(int i, string id) => new(new("meter", id), operation.Definition, i, i, 1, i + 1, 1,
        operation.Assumptions, operation.Guarantee, receiver.Contract, DateTimeOffset.UnixEpoch, Uncertain);
    void Frame(byte[] body, byte[] hash)
    {
        Span<byte> length = stackalloc byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(length, body.Length);
        log.Write(length);
        log.Write(body);
        log.Write(hash);
    }
    using (var put = db.Prepare("INSERT INTO receipts VALUES(?1,?2,?3)"))
    {
        for (int i = 0; i < n; i++)
        {
            var plan = Plan(i, i.ToString());
            byte[] first = Frames.Encode(plan);
            Frame(first, SHA256.HashData(first));
            byte[] body = Frames.Encode(plan with { Status = Completed });
            byte[] hash = SHA256.HashData(body);
            Frame(body, hash);
            put.Bind(1, plan.Key.RequestId);
            put.Bind(2, body);
            put.Bind(3, hash);
            put.Step();
            put.Reset();
        }
    }
    var lost = Plan(n, "lost");
    byte[] last = Frames.Encode(lost);
    Frame(last, SHA256.HashData(last));
    log.Flush(true);
    byte[] bytes = Frames.Encode(head with { State = n, Version = n, Stamp = Guid.NewGuid(), Pending = lost });
    byte[] token = SHA256.HashData(bytes);
    using (var update = db.Prepare("UPDATE live SET body=?1, seal=?2 WHERE k=1"))
    {
        update.Bind(1, bytes);
        update.Bind(2, token);
        update.Step();
        Check(db.Changes == 1);
    }
    using (var update = db.Prepare("UPDATE guard.latest SET seal=?1 WHERE k=1"))
    {
        update.Bind(1, token);
        update.Step();
        Check(db.Changes == 1);
    }
    db.Exec("COMMIT");
    using var count = db.Prepare("SELECT count(*) FROM receipts");
    Check(count.Step() && count.Long(0) == n);
}

sealed class Receiver : IReceiver<int>
{
    internal int Calls;
    public ReceiverContract Contract => new(ReplaySafety.None);
    public EffectOutcome Apply(RequestKey key, int effect, CancellationToken token)
    {
        Calls++;
        return key.RequestId == "next" && effect == 1 ? EffectOutcome.Confirmed
            : throw new InvalidOperationException("Unexpected dispatch");
    }
    public ValueTask<EffectOutcome> ApplyAsync(RequestKey key, int effect, CancellationToken token) =>
        new(Apply(key, effect, token));
}
