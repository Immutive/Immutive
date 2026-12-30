using Immutive.StateMachines;

internal enum Failure { None, Delayed, Lost, ThrowBefore, ThrowAfter, Blocked, Crash }

internal sealed class Device(int count, Failure failure = Failure.None, int affected = -1) : IReceiver<int>
{
    public ReceiverContract Contract => new(ReplaySafety.None);
    internal int[] Writes { get; } = new int[count];
    internal int Peak { get; private set; }
    private int active;
    private readonly Lock gate = new();
    internal TaskCompletionSource Arrived { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public EffectOutcome Apply(RequestKey key, int effect, CancellationToken token) =>
        Try(key, effect, false, token).GetAwaiter().GetResult();

    public ValueTask<EffectOutcome> ApplyAsync(RequestKey key, int effect, CancellationToken token) =>
        Try(key, effect, true, token);

    private async ValueTask<EffectOutcome> Try(RequestKey key, int effect, bool async, CancellationToken token)
    {
        int i = int.Parse(key.ResourceId);
        var problem = i == affected && key.RequestId == "A" ? failure : Failure.None;
        if (effect != 1 || key.RequestId is not ("A" or "B")) throw new InvalidDataException();
        lock (gate) Peak = Math.Max(Peak, ++active);
        try
        {
            if (problem == Failure.ThrowBefore) throw new LostReply();
            if (problem == Failure.Delayed)
            {
                if (async) await Task.Delay(50, token);
                else Thread.Sleep(50);
            }
            if (i != affected && failure is Failure.Blocked or Failure.Crash)
                await Arrived.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Interlocked.Increment(ref Writes[i]);
            if (failure == Failure.Crash) File.AppendAllText($"effect-{i}", key.RequestId);
            if (problem is Failure.Blocked or Failure.Crash)
            {
                Arrived.SetResult();
                await Release.Task.WaitAsync(TimeSpan.FromSeconds(20), token);
            }
            if (problem == Failure.ThrowAfter) throw new LostReply();
            return problem == Failure.Lost ? EffectOutcome.Unknown : EffectOutcome.Confirmed;
        }
        finally { lock (gate) active--; }
    }
}
