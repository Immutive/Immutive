using System.Buffers;
using System.Buffers.Binary;
using System.Diagnostics;
using System.Threading.Tasks.Sources;

public enum Fault { None, BeforeSend, Lost, ThrowBefore, ThrowAfter, ThrowOnReturn }

// Deterministic single-writer test port. The latest operation is enough because the
// editor blocks new writes until reconciliation. This is not a durable receipt log.
public sealed class Store : ISource<Lease>, IValueTaskSource<Receipt>
{
    byte[]? buffer;
    long acquired;
    Command lastWritten;
    ManualResetValueTaskSourceCore<Receipt> gate;
    Command queued;
    CancellationToken cancellation;
    bool outstanding;
    public bool Pause { get; set; }
    public bool Waiting { get; private set; }
    public Fault Fault { get; set; }
    public Action? BeforeWrite { get; set; }
    public Action? AfterWrite { get; set; }
    public Task? DelayReturn { get; set; }

    public int Saved { get; private set; } = 8;
    public int Sends { get; private set; }
    public int Rents { get; private set; }
    public int Returns { get; private set; }
    public bool InUse => buffer != null;
    public long HeldTicks { get; private set; }

    public Lease Rent()
    {
        if (InUse) throw new InvalidOperationException("Already leased");
        buffer = ArrayPool<byte>.Shared.Rent(sizeof(int));
        acquired = Stopwatch.GetTimestamp();
        return new Lease(this, ++Rents);
    }

    public Receipt Lookup(Command command)
    {
        if (InUse || command.Id.Value <= 0) return new(command, Delivery.Unknown);
        if (lastWritten == command) return new(command, Delivery.Written);
        // This port has no independent writer or delayed writes after release.
        return new(command, command.Id.Value > lastWritten.Id.Value ? Delivery.NotSent : Delivery.Unknown);
    }

    void Check(int generation)
    {
        if (!InUse || generation != Rents) throw new ObjectDisposedException(nameof(Lease));
    }

    internal Receipt Send(int generation, Command command, CancellationToken token)
    {
        Check(generation);
        if (token.IsCancellationRequested) return new(command, Delivery.CancelledBeforeSend);
        if (Fault == Fault.BeforeSend) return new(command, Delivery.NotSent);
        if (Fault == Fault.ThrowBefore) throw new IOException(nameof(Fault.ThrowBefore));
        BeforeWrite?.Invoke();
        Check(generation);
        if (token.IsCancellationRequested) return new(command, Delivery.CancelledBeforeSend);
        Sends++;
        BinaryPrimitives.WriteInt32LittleEndian(buffer, command.Quantity);
        Saved = BinaryPrimitives.ReadInt32LittleEndian(buffer);
        lastWritten = command;
        AfterWrite?.Invoke();
        if (Fault == Fault.ThrowAfter) throw new IOException(nameof(Fault.ThrowAfter));
        return new(command, Fault == Fault.Lost || token.IsCancellationRequested ? Delivery.Unknown : Delivery.Written);
    }

    internal ValueTask<Receipt> SendAsync(int generation, Command command, CancellationToken token)
    {
        Check(generation);
        if (!Pause) return new(Send(generation, command, token));
        if (outstanding) throw new InvalidOperationException("Second outstanding send");
        gate.Reset();
        queued = command;
        cancellation = token;
        Waiting = outstanding = true;
        return new(this, gate.Version);
    }

    // The caller observes an incomplete ValueTask first. A pump resumes it inline
    // without a thread-pool hop or a timer. No spinning, blocking or artificial sleep.
    public void Resume()
    {
        if (!Waiting) throw new InvalidOperationException("Nothing to resume");
        Waiting = false;
        Receipt result;
        try { result = Send(Rents, queued, cancellation); }
        catch (Exception ex) { gate.SetException(ex); return; }
        gate.SetResult(result);
    }

    Receipt IValueTaskSource<Receipt>.GetResult(short token)
    {
        if (!outstanding || Waiting || token != gate.Version) throw new InvalidOperationException();
        outstanding = false;
        cancellation = default;
        return gate.GetResult(token);
    }

    ValueTaskSourceStatus IValueTaskSource<Receipt>.GetStatus(short token) => gate.GetStatus(token);
    void IValueTaskSource<Receipt>.OnCompleted(Action<object?> continuation, object? state,
        short token, ValueTaskSourceOnCompletedFlags flags) => gate.OnCompleted(continuation, state, token, flags);

    internal void Release(int generation)
    {
        Check(generation);
        if (outstanding) throw new InvalidOperationException("Send is still using the lease");
        HeldTicks += Stopwatch.GetTimestamp() - acquired;
        ArrayPool<byte>.Shared.Return(buffer!);
        buffer = null;
        Returns++;
        if (Fault == Fault.ThrowOnReturn) throw new IOException(nameof(Fault.ThrowOnReturn));
    }
}

public readonly struct Lease : ILease<Command, Receipt>
{
    readonly Store owner;
    readonly int generation;

    internal Lease(Store owner, int generation) => (this.owner, this.generation) = (owner, generation);

    public Receipt Send(Command command, CancellationToken token) => owner.Send(generation, command, token);
    public ValueTask<Receipt> SendAsync(Command command, CancellationToken token) =>
        owner.SendAsync(generation, command, token);
    public void Dispose() => owner.Release(generation);
    public ValueTask DisposeAsync()
    {
        if (owner.DelayReturn is { } gate) return After(gate, owner, generation);
        Dispose();
        return default;
    }

    static async ValueTask After(Task gate, Store owner, int generation)
    {
        try { await gate; }
        finally { owner.Release(generation); }
    }
}
