using System.Threading.Tasks.Sources;

// Deterministic transport delays. Each suspended call returns an incomplete
// ValueTask. Resume advances exactly one transport boundary on the same thread.
public sealed partial class Store
{
    readonly Slot<Reader> openRead = new();
    readonly Slot<Writer> openWrite = new();
    readonly Slot<Snapshot> readingSlot = new();
    readonly Slot<Receipt> writingSlot = new();
    readonly Slot<bool> release = new();
    CancellationToken queuedToken;
    Change queuedChange;
    Receipt queuedReceipt;

    public Point Pauses { get; init; }
    public Point Waiting { get; private set; }
    public Point Paused { get; private set; }

    bool Delay(Point point, CancellationToken token)
    {
        if (Waiting != Point.None) throw new InvalidOperationException("overlapping requests");
        if ((Pauses & point) == 0) return false;
        Waiting = point;
        Paused |= point;
        queuedToken = token;
        return true;
    }

    public ValueTask<Reader> OpenReadAsync(CancellationToken token) =>
        Delay(Point.OpenRead, token) ? openRead.Begin() : new(OpenRead(token));
    public ValueTask<Writer> OpenWriteAsync(CancellationToken token) =>
        Delay(Point.OpenWrite, token) ? openWrite.Begin() : new(OpenWrite(token));

    internal ValueTask<Snapshot> ReadAsync(int generation, CancellationToken token)
    {
        Check(generation, true);
        return Delay(Point.Read, token) ? readingSlot.Begin() : new(Read(generation, token));
    }

    internal ValueTask<Receipt> CommitAsync(int generation, Change change, CancellationToken token)
    {
        Check(generation, false);
        if (Delay(Point.Write, token))
        {
            queuedChange = change;
            return writingSlot.Begin();
        }
        var result = Apply(generation, change, token);
        if (result.Status != Delivery.Written) return new(result);
        if (!Delay(Point.Ack, token)) return new(Acknowledge(result, token));
        queuedReceipt = result;
        return writingSlot.Begin();
    }

    internal ValueTask ReleaseAsync(int generation, bool read)
    {
        Check(generation, read);
        if (Delay(read ? Point.CloseRead : Point.CloseWrite, default)) return release.BeginVoid();
        Release(generation, read);
        return default;
    }

    public void Resume()
    {
        Point point = Waiting;
        var token = queuedToken;
        queuedToken = default;
        Waiting = Point.None;
        switch (point)
        {
            case Point.OpenRead:
                try { openRead.Finish(OpenRead(token)); }
                catch (Exception e) { openRead.Fail(e); }
                break;
            case Point.OpenWrite:
                try { openWrite.Finish(OpenWrite(token)); }
                catch (Exception e) { openWrite.Fail(e); }
                break;
            case Point.Read:
                try
                {
                    if (Lane == Lane.DoubleRead) Read(Rents, token);
                    readingSlot.Finish(Read(Rents, token));
                }
                catch (Exception e) { readingSlot.Fail(e); }
                break;
            case Point.Write:
            case Point.Ack:
                try
                {
                    var result = point == Point.Write ? Apply(Rents, queuedChange, token) : queuedReceipt;
                    if (result.Status == Delivery.Written)
                    {
                        // The same CommitAsync is still outstanding while the reply is delayed.
                        if (point == Point.Write && Delay(Point.Ack, token))
                        {
                            queuedReceipt = result;
                            return;
                        }
                        result = Acknowledge(result, Lane == Lane.IgnoreCancel ? default : token);
                    }
                    writingSlot.Finish(result);
                }
                catch (Exception e) { writingSlot.Fail(e); }
                break;
            case Point.CloseRead:
            case Point.CloseWrite:
                try { Release(Rents, point == Point.CloseRead); }
                catch (Exception e) { release.Fail(e); return; }
                release.Finish(true);
                break;
            default: throw new InvalidOperationException("nothing pending");
        }
    }

    sealed class Slot<T> : IValueTaskSource<T>, IValueTaskSource
    {
        ManualResetValueTaskSourceCore<T> source;
        public ValueTask<T> Begin() { source.Reset(); return new(this, source.Version); }
        public ValueTask BeginVoid() { source.Reset(); return new(this, source.Version); }
        public void Finish(T value) => source.SetResult(value);
        public void Fail(Exception error) => source.SetException(error);
        public T GetResult(short token) => source.GetResult(token);
        void IValueTaskSource.GetResult(short token) => source.GetResult(token);
        public ValueTaskSourceStatus GetStatus(short token) => source.GetStatus(token);
        public void OnCompleted(Action<object?> continuation, object? state, short token,
                                ValueTaskSourceOnCompletedFlags flags) =>
            source.OnCompleted(continuation, state, token, flags);
    }
}
