using System.Buffers;
using System.Buffers.Binary;
using System.Diagnostics;

[Flags]
public enum Point
{
    None = 0, OpenRead = 1, Read = 2, CloseRead = 4, OpenWrite = 8,
    Write = 16, Ack = 32, CloseWrite = 64, All = 127
}

// Serialized in-memory test port. There is one active editor and one outstanding
// request at most. A competing writer can update the same stock revision.
public sealed partial class Store : IPort<Reader, Writer>
{
    int others = 10;
    Change lastWritten;
    int lastVersion;
    byte[]? buffer;
    bool reading;
    long start;
    public int Saved { get; private set; } = 8;
    public int Version { get; private set; } = 1;
    public int Reads { get; private set; }
    public int Writes { get; private set; }
    public int Rents { get; private set; }
    public int Returns { get; private set; }
    public long ReadTicks { get; private set; }
    public long WriteTicks { get; private set; }
    public bool InUse => buffer != null;
    public bool LoseReply { get; set; }
    public Action<Point>? OnPoint { get; set; }
    public Point Visited { get; private set; }

    void Visit(Point point)
    {
        Visited |= point;
        OnPoint?.Invoke(point);
    }

    public void Compete()
    {
        // Release another order's stock. The version still changes even though more fits.
        if (others == 0) throw new InvalidOperationException();
        others--;
        Version++;
    }

    public Receipt Lookup(Change change)
    {
        Record(Request("Lookup", change));
        if (InUse || change.Id.Value <= 0) return new(change, Delivery.Unknown, 0);
        if (lastWritten == change) return new(change, Delivery.Written, lastVersion);
        // No independent work can still commit after release in this test port.
        return new(change, change.Id.Value > lastWritten.Id.Value ? Delivery.NotSent : Delivery.Unknown, 0);
    }

    int Acquire(bool read, CancellationToken token)
    {
        if (InUse || Waiting != Point.None) throw new InvalidOperationException("overlapping leases");
        Visit(read ? Point.OpenRead : Point.OpenWrite);
        token.ThrowIfCancellationRequested();
        buffer = ArrayPool<byte>.Shared.Rent(sizeof(int));
        start = Stopwatch.GetTimestamp();
        reading = read;
        Record(read ? "RentR" : "RentW");
        return ++Rents;
    }

    [Suspend]
    public Reader OpenRead(CancellationToken token) => new(this, Acquire(true, token));
    [Suspend]
    public Writer OpenWrite(CancellationToken token) => new(this, Acquire(false, token));

    void Check(int generation, bool read)
    {
        if (generation != Rents || !InUse || read != reading) throw new ObjectDisposedException("lease");
        if (Waiting != Point.None) throw new InvalidOperationException("lease still in use");
    }

    internal void Release(int generation, bool read)
    {
        Check(generation, read);
        try { Visit(read ? Point.CloseRead : Point.CloseWrite); }
        finally
        {
            long duration = Stopwatch.GetTimestamp() - start;
            if (read) ReadTicks += duration;
            else WriteTicks += duration;
            ArrayPool<byte>.Shared.Return(buffer!);
            buffer = null;
            Returns++;
            Record(read ? "ReturnR" : "ReturnW");
        }
    }

    internal Snapshot Read(int generation, CancellationToken token)
    {
        Check(generation, true);
        Visit(Point.Read);
        token.ThrowIfCancellationRequested();
        Reads++;
        Record($"Read({Version},{others},{Saved})");
        BinaryPrimitives.WriteInt32LittleEndian(buffer, others);
        return new Snapshot(Version, 40, BinaryPrimitives.ReadInt32LittleEndian(buffer), Saved);
    }

    Receipt Apply(int generation, Change change, CancellationToken token)
    {
        Check(generation, false);
        Visit(Point.Write);
        if (token.IsCancellationRequested) return new(change, Delivery.CancelledBeforeWrite, 0);
        Writes++;
        Record(Request("Write", change));
        // The version test and mutation are one indivisible step in this serialized port.
        if (Version != change.ExpectedVersion && Lane != Lane.IgnoreConflict)
            return new(change, Delivery.Conflict, Version);
        if (change.Quantity < 1 || change.Quantity > 40 - others)
            throw new InvalidOperationException("invalid write");
        BinaryPrimitives.WriteInt32LittleEndian(buffer, change.Quantity);
        Saved = BinaryPrimitives.ReadInt32LittleEndian(buffer);
        lastWritten = change;
        lastVersion = ++Version;
        return new(change, Delivery.Written, lastVersion);
    }

    Receipt Acknowledge(Receipt result, CancellationToken token)
    {
        Record("Ack");
        Visit(Point.Ack);
        if (Lane == Lane.ForgetTicket && LoseReply) lastWritten = default;
        return LoseReply || token.IsCancellationRequested
            ? new(result.Request, Delivery.Unknown, 0) : result;
    }

    internal Receipt Commit(int generation, Change change, CancellationToken token)
    {
        var result = Apply(generation, change, token);
        return result.Status == Delivery.Written ? Acknowledge(result, token) : result;
    }
}

public readonly struct Reader : IRead<Snapshot>
{
    readonly Store store;
    readonly int generation;
    internal Reader(Store store, int generation) => (this.store, this.generation) = (store, generation);

    [Suspend]
    public Snapshot Read(CancellationToken token) => store.Read(generation, token);
    public ValueTask<Snapshot> ReadAsync(CancellationToken token) => store.ReadAsync(generation, token);
    public void Dispose() => store.Release(generation, true);
    public ValueTask DisposeAsync() => store.ReleaseAsync(generation, true);
}

public readonly struct Writer : IWrite<Change, Receipt>
{
    readonly Store store;
    readonly int generation;
    internal Writer(Store store, int generation) => (this.store, this.generation) = (store, generation);

    [Suspend]
    public Receipt Commit(Change change, CancellationToken token) => store.Commit(generation, change, token);
    public ValueTask<Receipt> CommitAsync(Change change, CancellationToken token) =>
        store.CommitAsync(generation, change, token);
    public void Dispose() => store.Release(generation, false);
    public ValueTask DisposeAsync() => store.ReleaseAsync(generation, false);
}
