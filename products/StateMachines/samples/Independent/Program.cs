using Immutive.StateMachines;
using Immutive.StateMachines.Recovery;
using Journal = Immutive.StateMachines.Recovery.OperationJournal<int, int, int>;

// Two independent counters have no shared limit or external ordering requirement.
// Start one attempt per owner. A real host must also bound the number of active owners.
var increment = new Operation<int, int, int>(
    new(0, (n, delta) => Decision.Accept(checked(n + delta), delta)), "add/v1");
using var west = new Journal("west", 0);
using var east = new Journal("east", 0);
using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
var slow = increment.Bind(west, new Counter(stall: true));
var fast = increment.Bind(east, new Counter(stall: false));

Task<Execution<int>>[] attempts =
[
    slow.ExecuteAsync("A", 0, 1, deadline.Token).AsTask(),
    fast.ExecuteAsync("A", 0, 1).AsTask()
];
await foreach (var attempt in Task.WhenEach(attempts))
{
    try
    {
        var receipt = await attempt;
        if (attempt != attempts[1] || receipt.Status != ExecutionStatus.Completed ||
            slow.Current.PendingRequestId != "A")
            throw new InvalidOperationException("Expected the independent confirmation first.");
        var next = await fast.ExecuteAsync("B", fast.Current.Version, 1);
        Console.WriteLine($"east {next.Status} {next.State}");
        deadline.Cancel(); // Simulate an early stop while the other response is missing.
    }
    catch (OperationCanceledException) when (attempt == attempts[0] && deadline.IsCancellationRequested)
    {
        // Cancellation cannot retract the remote increment. Freeze it for reconciliation.
        Console.WriteLine($"west {slow.RequestReview(new("west", "A"), 0).Status}");
    }
}

sealed class Counter(bool stall) : IReceiver<int>
{
    private int value;
    public ReceiverContract Contract => new(ReplaySafety.None);

    public EffectOutcome Apply(RequestKey key, int delta, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        value = checked(value + delta);
        return stall ? EffectOutcome.Unknown : EffectOutcome.Confirmed;
    }

    public async ValueTask<EffectOutcome> ApplyAsync(RequestKey key, int delta, CancellationToken token)
    {
        var outcome = Apply(key, delta, token);
        if (stall) await Task.Delay(Timeout.InfiniteTimeSpan, token);
        return outcome;
    }
}
