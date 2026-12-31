using Immutive.StateMachines;
using Immutive.StateMachines.Recovery;

internal static class Defaults
{
    internal static async Task Check()
    {
        var add = new Operation<int, int, int>(
            new(0, (s, delta) => Decision.Accept(s + delta, delta)), "add/v1");
        var output = new SyncOnly();
        using var journal = new OperationJournal<int, int, int>("counter", 0);
        var runner = add.Bind(journal, output);
        if (runner.Analysis.LastSafeRetry != null || runner.Analysis.CompletionSupported ||
            runner.Analysis.Guarantee != Guarantee.AtMostOnce)
            throw new InvalidOperationException("Default operation promised unsafe retries.");
        if ((await runner.ExecuteAsync("first", 0, 2)).Status != ExecutionStatus.Uncertain ||
            (await runner.ResumeAsync("first")).Status != ExecutionStatus.NeedsReview || output.Total != 2)
            throw new InvalidOperationException("A lost response must not duplicate the delta.");

        var day = TimeSpan.FromDays(1);
        var limit = new Assumptions(day * 2, TimeSpan.FromSeconds(1), true)
            .Analyze(Guarantee.AtMostOnce, new(ReplaySafety.Deduplicated, day));
        if (limit.LastSafeRetry != day - TimeSpan.FromSeconds(1) - TimeSpan.FromTicks(1))
            throw new InvalidOperationException("Exclusive retention boundary was lost.");
        var largest = new Assumptions(TimeSpan.MaxValue, null, true)
            .Analyze(Guarantee.SameOutcome, new(ReplaySafety.Idempotent));
        if (largest.LastSafeRetry != TimeSpan.MaxValue)
            throw new InvalidOperationException("Idempotent retries should obey the host limit.");
    }

    private sealed class SyncOnly : IReceiver<int>
    {
        public int Total { get; private set; }
        public ReceiverContract Contract => new(ReplaySafety.Deduplicated, TimeSpan.FromDays(1));
        public EffectOutcome Apply(RequestKey key, int amount, CancellationToken token)
        {
            Total += amount;
            return EffectOutcome.Unknown;
        }
    }
}
