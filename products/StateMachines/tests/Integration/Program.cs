using Immutive.StateMachines;
using Immutive.StateMachines.Recovery;

static void Check(bool value, string reason)
{
    if (!value) throw new InvalidOperationException(reason);
}

static ContractAnalysis Analyze(long window, long delay, long retention) =>
    new Assumptions(TimeSpan.FromTicks(window), TimeSpan.FromTicks(delay), true)
        .Analyze(Guarantee.AtMostOnce, new(ReplaySafety.Deduplicated, TimeSpan.FromTicks(retention)));

Check(!Analyze(2, 1, 3).CanReplay(TimeSpan.FromTicks(2)), "expiry is exclusive");
Check(Analyze(2, 1, 4).CanReplay(TimeSpan.FromTicks(2)), "lost safe retry");
Check(!Analyze(1, 1, 4).CanReplay(TimeSpan.FromTicks(2)), "past retry budget");
Check(!Analyze(2, 1, 4).CanReplay(TimeSpan.FromTicks(-1)), "clock rollback");
Check(!Analyze(long.MaxValue, 1, long.MaxValue).CoversWindow, "overflow");
var bounds = new Assumptions(TimeSpan.FromHours(48), TimeSpan.Zero, true);
var shortMemory = new ReceiverContract(ReplaySafety.Deduplicated, TimeSpan.FromDays(1));
var longMemory = new ReceiverContract(ReplaySafety.Deduplicated, TimeSpan.FromDays(3));
var overwrite = new ReceiverContract(ReplaySafety.Idempotent);
Check(!bounds.Analyze(Guarantee.AtMostOnce, overwrite).CanReplay(TimeSpan.Zero), "physical duplicate");
Check(bounds.Analyze(Guarantee.SameOutcome, overwrite).CoversWindow, "idempotent replay");
Check(!bounds.Analyze(Guarantee.AtMostOnce, shortMemory).CoversWindow, "short retention");
Check(bounds.Analyze(Guarantee.AtMostOnce, longMemory).CompletionSupported, "adequate retention");
Check(!(bounds with { RecoveryWithinWindow = false }).Analyze(Guarantee.AtMostOnce, longMemory)
    .CompletionSupported, "safety alone implied progress");
Check(!(bounds with { MaximumDelay = null }).Analyze(Guarantee.AtMostOnce, longMemory)
    .CanReplay(TimeSpan.Zero), "unknown maximum delay");
Check(!bounds.Analyze(Guarantee.AtMostOnce, new(ReplaySafety.Deduplicated)).CanReplay(TimeSpan.Zero),
    "missing retention");
Check(Analyze(1, 1, 2).RequiredRetention == TimeSpan.FromTicks(3), "retention equation");
Check(Analyze(long.MaxValue, 1, 1).RequiredRetention == null, "retention overflow");

if (args.Length != 0)
{
    using var rows = new StreamWriter(args[0]);
    rows.WriteLine("window,delay,retention,elapsed,allowed");
    foreach (long window in new long[] { 0, 2, 4, 10 })
    foreach (long delay in new long[] { 0, 1, 3 })
    foreach (long retention in new long[] { 1, 2, 3, 4, 6, 10 })
    foreach (long elapsed in new long[] { 0, 1, 2, 3, 4, 5, 10 })
    {
        var allowed = Analyze(window, delay, retention).CanReplay(TimeSpan.FromTicks(elapsed));
        rows.WriteLine($"{window},{delay},{retention},{elapsed},{(allowed ? 1 : 0)}");
    }
}
Console.WriteLine("Replay boundaries passed.");
await Defaults.Check();
await Faults.Run();
Review.Test();
ReviewFaults.Test();
Serialization.Test();
StorageLimits.Check();
Search.Run(args.Length > 1 ? args[1] : null);
