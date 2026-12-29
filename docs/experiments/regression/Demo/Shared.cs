// No generator in this lane. The two drivers share a typed read/decide/write protocol.
public interface IFlow<TIntent, TSnapshot, TChange, TReceipt, TResult>
{
    bool TryBegin(CancellationToken token, out TIntent intent, out TResult stop);
    bool Plan(TIntent intent, TSnapshot snapshot, CancellationToken token, out TChange change, out TResult stop);
    bool TryDispatch(TChange change, CancellationToken token, out TResult stop);
    bool Dispatched { get; }
    TResult Complete(TChange change, TReceipt receipt);
    TResult Cancelled();
    void End();
}

public interface IPort<TReader, TWriter>
{
    TReader OpenRead(CancellationToken token);
    TWriter OpenWrite(CancellationToken token);
    ValueTask<TReader> OpenReadAsync(CancellationToken token);
    ValueTask<TWriter> OpenWriteAsync(CancellationToken token);
}

public interface IRead<T> : IDisposable, IAsyncDisposable
{
    T Read(CancellationToken token);
    ValueTask<T> ReadAsync(CancellationToken token);
}

public interface IWrite<T, TReceipt> : IDisposable, IAsyncDisposable
{
    TReceipt Commit(T change, CancellationToken token);
    ValueTask<TReceipt> CommitAsync(T change, CancellationToken token);
}

internal static class Driver<TIntent, TSnapshot, TChange, TReceipt, TResult, TReader, TWriter>
    where TReader : struct, IRead<TSnapshot>
    where TWriter : struct, IWrite<TChange, TReceipt>
{
    public static TResult Run(IFlow<TIntent, TSnapshot, TChange, TReceipt, TResult> flow,
                              IPort<TReader, TWriter> port, CancellationToken token)
    {
        if (!flow.TryBegin(token, out var intent, out var stop)) return stop;
        try
        {
            TSnapshot snapshot;
            using (var reader = port.OpenRead(token))
                snapshot = reader.Read(token);
            if (!flow.Plan(intent, snapshot, token, out var change, out stop)) return stop;
            using (var writer = port.OpenWrite(token))
            {
                if (!flow.TryDispatch(change, token, out stop)) return stop;
                var receipt = writer.Commit(change, token);
                return flow.Complete(change, receipt);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested && !flow.Dispatched)
        {
            return flow.Cancelled();
        }
        finally { flow.End(); }
    }

    public static async ValueTask<TResult> RunAsync(IFlow<TIntent, TSnapshot, TChange, TReceipt, TResult> flow,
                                                   IPort<TReader, TWriter> port, CancellationToken token)
    {
        if (!flow.TryBegin(token, out var intent, out var stop)) return stop;
        try
        {
            TSnapshot snapshot;
            await using (var reader = await port.OpenReadAsync(token))
                snapshot = await reader.ReadAsync(token);
            if (!flow.Plan(intent, snapshot, token, out var change, out stop)) return stop;
            await using (var writer = await port.OpenWriteAsync(token))
            {
                if (!flow.TryDispatch(change, token, out stop)) return stop;
                var receipt = await writer.CommitAsync(change, token);
                return flow.Complete(change, receipt);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested && !flow.Dispatched)
        {
            return flow.Cancelled();
        }
        finally { flow.End(); }
    }
}
