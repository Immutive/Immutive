// One synchronous step plus at most one external request. No boxing or captured delegates.
public readonly struct Step<TCommand, TResult> where TCommand : struct where TResult : struct
{
    readonly TCommand command;
    readonly TResult result;
    readonly bool send;

    private Step(bool send, TCommand command, TResult result) =>
        (this.send, this.command, this.result) = (send, command, result);

    public static Step<TCommand, TResult> Send(TCommand command) => new(true, command, default);
    public static Step<TCommand, TResult> Stop(TResult result) => new(false, default, result);
    public bool TrySend(out TCommand value) { value = command; return send; }
    public TResult Verdict => !send ? result : throw new InvalidOperationException();
}

public interface IOperation<TCommand, TReply, TResult> where TCommand : struct where TResult : struct
{
    Step<TCommand, TResult> Begin(CancellationToken token);
    TResult Complete(TCommand command, TReply reply);
    void Interrupted(TCommand command);
}

public interface ISource<TLease>
{
    TLease Rent();
}

public interface ILease<TCommand, TReply> : IDisposable, IAsyncDisposable
{
    TReply Send(TCommand command, CancellationToken token);
    ValueTask<TReply> SendAsync(TCommand command, CancellationToken token);
}

// The reusable baseline has two small drivers, no domain types and no generator.
internal static class Driver<TCommand, TReply, TResult, TLease>
    where TCommand : struct where TResult : struct
    where TLease : struct, ILease<TCommand, TReply>
{
    public static TResult Run(IOperation<TCommand, TReply, TResult> operation,
                              ISource<TLease> source, CancellationToken token)
    {
        var step = operation.Begin(token);
        if (!step.TrySend(out var command)) return step.Verdict;
        try
        {
            using var lease = source.Rent();
            var reply = lease.Send(command, token);
            return operation.Complete(command, reply);
        }
        finally { operation.Interrupted(command); }
    }

    public static async ValueTask<TResult> RunAsync(IOperation<TCommand, TReply, TResult> operation,
                                                   ISource<TLease> source, CancellationToken token)
    {
        var step = operation.Begin(token);
        if (!step.TrySend(out var command)) return step.Verdict;
        try
        {
            await using var lease = source.Rent();
            var reply = await lease.SendAsync(command, token);
            return operation.Complete(command, reply);
        }
        finally { operation.Interrupted(command); }
    }
}
