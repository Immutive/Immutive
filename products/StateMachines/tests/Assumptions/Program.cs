using Immutive.StateMachines;
using Immutive.StateMachines.Recovery;
using static Immutive.StateMachines.Recovery.ExecutionStatus;
using static System.TimeSpan;
using Entry = Immutive.StateMachines.Recovery.JournalEntry<int, int, int>;

// The receiver can dispense the last unit. Only the owner enforces inventory.
// Different request IDs are distinct operations even on a deduplicating receiver.
internal static class Program
{
    private static Operation<int, int, int> Define(Assumptions bounds) =>
        new(new(1, (stock, units) => Decision.Accept(stock - units, units), stock => stock >= 0),
            "stock/1", bounds, Guarantee.AtMostOnce);

    private enum Command { A, B, LoseA, LoseB, DropA, DropB, ResumeA, ResumeB, Expire, Restart }

    private static readonly Operation<int, int, int> Stock = Define(new(FromTicks(1), Zero, true));

    public static void Main()
    {
        var alphabet = Enum.GetValues<Command>();
        int traces = 0;
        foreach (var first in alphabet)
        foreach (var second in alphabet)
        foreach (var third in alphabet)
        foreach (var last in alphabet)
        {
            CheckHistory([first, second, third, last]);
            traces++;
        }
        Check(traces == 10_000, "incomplete command alphabet");
        Console.WriteLine($"Admission and recovery matched the one-unit model on {traces} four-step histories.");
        CheckArrivals();
        CheckOwnership();
    }

    private static void CheckHistory(Command[] history)
    {
        var reference = new OneUnit();
        var device = new Device(retention: 2);
        List<Entry> log = [];
        OperationJournal<int, int, int> Open() => new("stock", 1, log.Add, log);
        var journal = Open();
        try
        {
            var runner = Stock.Bind(journal, device, device);
            foreach (var action in history)
            {
                if (action == Command.Restart)
                {
                    journal.Dispose();
                    journal = Open();
                    runner = Stock.Bind(journal, device, device);
                }
                else if (action == Command.Expire)
                {
                    device.Tick += 2;
                    reference.Expire();
                }
                else
                {
                    var id = action is Command.A or Command.LoseA or Command.DropA or Command.ResumeA ? "A" : "B";
                    bool resume = action is Command.ResumeA or Command.ResumeB;
                    device.Drop = action is Command.DropA or Command.DropB;
                    device.LoseReply = action is Command.LoseA or Command.LoseB;
                    var expected = reference.Observe(id, resume, device.Drop, device.LoseReply);
                    var result = resume ? runner.Resume(id) : runner.Execute(id, 0, 1);
                    bool hasState = expected is Completed or Uncertain or NeedsReview;
                    if (result.Status != expected || result.HasState != hasState ||
                        (result.HasState && result.State != reference.Local.State))
                        throw new InvalidOperationException($"{string.Join(", ", history)} at {action}: expected {expected}, got {result.Status}");
                }

                if (runner.Current != reference.Local || device.Sends != reference.Sends ||
                    device.Dispensed != reference.Dispensed || log.Count != reference.Records ||
                    journal.Pending?.Status != reference.Pending)
                    throw new InvalidOperationException($"Unexpected observation after {action} in {string.Join(", ", history)}");
            }
        }
        finally { journal.Dispose(); }
    }

    // No journal or transition rule. Of two contenders for the same original unit,
    // the first submission owns it until confirmation or external reconciliation.
    private sealed class OneUnit
    {
        private string? owner;
        private bool confirmed, expired;
        public int Sends, Dispensed;
        public ResourceSnapshot<int> Local => confirmed ? new(1, 0, null) : new(0, 1, owner);
        public ExecutionStatus? Pending { get; private set; }
        public int Records => owner == null ? 0 : confirmed || Pending == NeedsReview ? 2 : 1;

        public void Expire() => expired = owner != null;

        public ExecutionStatus Observe(string id, bool resume, bool drop, bool loseReply)
        {
            if (resume && owner != id) return NotFound;
            owner ??= id;
            if (confirmed) return owner == id ? Completed : Conflict;
            if (owner != id) return Busy;
            if (expired)
            {
                Pending = NeedsReview;
                return NeedsReview;
            }

            Sends++;
            if (!drop) Dispensed = 1;
            confirmed = !drop && !loseReply;
            Pending = confirmed ? null : Uncertain;
            return confirmed ? Completed : Uncertain;
        }
    }

    // Enumerate both delivery times independently. The receiver forgets its first
    // arrival after R ticks. Either the first call or its retry can arrive first.
    private static bool AllOrdersSafe(int elapsed, int delay, int retention)
    {
        for (int first = 0; first <= delay; first++)
        for (int second = elapsed; second <= elapsed + delay; second++)
            if (Math.Abs(first - second) >= retention) return false;
        return true;
    }

    private static void CheckArrivals()
    {
        int cases = 0, sent = 0;
        foreach (bool recovery in new[] { false, true })
        for (int window = 0; window <= 3; window++)
        for (int delay = 0; delay <= 2; delay++)
        for (int retention = 1; retention <= 6; retention++)
        for (int elapsed = -1; elapsed <= 5; elapsed++)
        {
            var op = Define(new(FromTicks(window), FromTicks(delay), recovery));
            var device = new Device(retention) { LoseReply = true };
            var analysis = op.Analyze(device.Contract);
            bool all = Enumerable.Range(0, window + 1).All(e => AllOrdersSafe(e, delay, retention));
            bool safe = elapsed >= 0 && elapsed <= window && AllOrdersSafe(elapsed, delay, retention);

            using var journal = new OperationJournal<int, int, int>("stock", 1);
            var runner = op.Bind(journal, device, device);
            Check(runner.Execute("A", 0, 1).Status == Uncertain, "lost reply");
            device.Tick = elapsed;
            device.LoseReply = false;
            var result = runner.Resume("A");
            if (analysis.CanReplay(FromTicks(elapsed)) != safe || analysis.CoversWindow != all ||
                analysis.CompletionSupported != (recovery && all) || result.Status != (safe ? Completed : NeedsReview) ||
                device.Dispensed != 1 || device.Sends != (safe ? 2 : 1))
                throw new InvalidOperationException($"W={window}, D={delay}, R={retention}, E={elapsed}, recovery={recovery}");
            if (device.Sends == 2) sent++;
            cases++;
        }
        Check(cases == 1008 && sent > 0 && sent < cases, "missing replay boundary");
        Console.WriteLine($"Arrival checks: {cases} cases, {sent} replays, {cases - sent} stopped for review.");
    }

    private static void CheckOwnership()
    {
        List<Entry> log = [];
        var device = new Device(retention: 2) { LoseReply = true };
        using (var original = new OperationJournal<int, int, int>("stock", 1, log.Add))
            Check(Stock.Bind(original, device, device).Execute("A", 0, 1).Status == Uncertain, "lost reply");

        device.LoseReply = false;
        using var complete = new OperationJournal<int, int, int>("stock", 1, log.Add, log);
        Check(Stock.Bind(complete, device, device).Execute("B", 0, 1).Status == Busy &&
            device.Dispensed == 1, "accepted B after restart with A pending");

        // Deliberately violate the custom store's exclusive ownership and freshness
        // preconditions. A second process sees an empty prefix of the same log.
        using var stale = new OperationJournal<int, int, int>("stock", 1, log.Add, []);
        var answer = Stock.Bind(stale, device, device).Execute("B", 0, 1);
        Check(answer.Status == Completed && device.Dispensed == 2, "stale owner counterexample changed");
        try
        {
            using var invalid = new OperationJournal<int, int, int>("stock", 1, log.Add, log);
        }
        catch (InvalidDataException)
        {
            Console.WriteLine("Stale owner reproduced two effects for one unit. The conflicting log failed to reopen.");
            return;
        }
        throw new InvalidOperationException("Conflicting history accepted.");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private sealed class Device(int retention) : TimeProvider, IReceiver<int>
    {
        private readonly Dictionary<RequestKey, int> first = [];
        public int Tick, Sends, Dispensed;
        public bool Drop, LoseReply;
        public ReceiverContract Contract => new(ReplaySafety.Deduplicated, FromTicks(retention));
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch.AddTicks(Tick);

        public EffectOutcome Apply(RequestKey key, int effect, CancellationToken token)
        {
            Sends++;
            if (Drop) return EffectOutcome.Unknown;
            if (!first.TryGetValue(key, out int start) || Tick - start >= retention)
            {
                first[key] = Tick;
                Dispensed += effect;
            }
            return LoseReply ? EffectOutcome.Unknown : EffectOutcome.Confirmed;
        }

        public ValueTask<EffectOutcome> ApplyAsync(RequestKey key, int effect, CancellationToken token) =>
            new(Apply(key, effect, token));
    }
}
