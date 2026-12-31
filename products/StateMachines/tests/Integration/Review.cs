using Immutive.StateMachines;
using Immutive.StateMachines.Recovery;
using static Immutive.StateMachines.Recovery.ExecutionStatus;
using Entry = Immutive.StateMachines.Recovery.JournalEntry<int, int, int>;

internal static class Review
{
    public static void Test()
    {
        foreach (var outcome in new[] { Resolution.Applied, Resolution.NotAppliedAndFenced })
        {
            var expected = outcome == Resolution.Applied ? Completed : NotApplied;
            int value = outcome == Resolution.Applied ? 5 : 8;
            List<Entry> saved = [];
            var key = new RequestKey("device", "A");
            var evidence = new ResolutionEvidence(key, 0, outcome, "service ticket 42");
            var endpoint = new Port();
            var operation = new Operation<int, int, int>(
                new(8, (s, i) => Decision.Accept(s - i, i), s => s >= 0),
                "stock/v1", new(TimeSpan.FromMinutes(1), TimeSpan.Zero, true), Guarantee.AtMostOnce);
            using (var journal = new OperationJournal<int, int, int>("device", 8, saved.Add))
            {
                var owner = operation.Bind(journal, endpoint);
                Check(owner.Execute("A", 0, 3).Status == Uncertain);
                Check(owner.Resolve(evidence).Status == Conflict);
                Check(owner.RequestReview(key, 1).Status == Conflict);
                Check(owner.RequestReview(key, 0).Status == NeedsReview);
                Check(owner.RequestReview(key, 0).Status == NeedsReview);
                Check(saved.Count == 2 && journal.Pending?.Effect == 3);
            }
            using var reopened = new OperationJournal<int, int, int>("device", 8, saved.Add, saved);
            var app = operation.Bind(reopened, endpoint);
            Check(app.Resume("A").Status == NeedsReview && endpoint.Calls == 1);
            Check(app.Resolve(evidence with { Key = new("other", "A") }).Status == Conflict);
            Check(app.Resolve(evidence with { Version = 99 }).Status == Conflict);
            Check(app.Execute("B", 0, 3).Status == Busy && saved.Count == 2);
            Throws<ArgumentNullException>(() => app.Resolve(null!));
            Throws<ArgumentException>(() => app.Resolve(evidence with { Reference = " " }));
            var answer = app.Resolve(evidence);
            Check(answer.Status == expected && answer.State == value && endpoint.Calls == 1);
            Check(saved.Count == 3 && saved[2].Evidence == evidence);
            Check(app.Current == new ResourceSnapshot<int>(1, value, null));
            Check(app.Execute("B", 0, 1).Status == Conflict);
            Check(app.Execute("B", 1, 1).Status == Completed);
            Check(app.Resume("A").Status == expected && app.Execute("A", 0, 3).State == value);
            Check(app.Resolve(evidence).Status == expected);
            Check(app.Resolve(evidence with { Reference = "other" }).Status == Conflict);
            Check(app.Current == new ResourceSnapshot<int>(2, value - 1, null));
            Check(endpoint.Calls == 2 && saved.Count == 5 && reopened.Pending == null);
            using var replay = new OperationJournal<int, int, int>("device", 8, saved.Add, saved);
            Check(replay.Current == app.Current && replay.FindResolution("A") == evidence);
            Check(operation.Bind(replay, endpoint).Resume("A").Status == expected);
            Throws<InvalidDataException>(() => new OperationJournal<int, int, int>("device", 8, saved.Add,
                [saved[0], saved[1], saved[2] with { Evidence = null }]));
            Throws<InvalidDataException>(() => new OperationJournal<int, int, int>("device", 8, saved.Add,
                [saved[0], saved[1], saved[2] with { Evidence = evidence with { Reference = "" } }]));
            Throws<InvalidDataException>(() => new OperationJournal<int, int, int>("device", 8, saved.Add,
                [saved[0], saved[1], saved[2] with { Evidence = evidence with { Key = new("device", "B") } }]));
            Throws<InvalidDataException>(() => new OperationJournal<int, int, int>("device", 8, saved.Add,
                [saved[0], saved[2]]));
            Throws<InvalidDataException>(() => new OperationJournal<int, int, int>("device", 8, saved.Add,
                [saved[0] with { Evidence = evidence }]));
            reopened.Dispose();
            Throws<ObjectDisposedException>(() => app.Resume("A"));
            Throws<ObjectDisposedException>(() => _ = app.Current);
        }
        CheckCommandCount();
        CheckDifferentPolicies();
        Console.WriteLine("Applied and fenced non-application preserved across restart, no resend or rollback.");
    }

    private static void CheckCommandCount()
    {
        var transition = new Transition<int, int, int>(0, (s, n) => n switch
        {
            0 => Decision.Accept(s + 1),
            1 => Decision.Accept(s + 1, 7),
            _ => Decision.Accept(s + 1, 7, 9)
        });
        var operation = new Operation<int, int, int>(transition, "single");
        List<Entry> log = [];
        using var journal = new OperationJournal<int, int, int>("counter", 0, log.Add);
        var port = new Port();
        var owner = operation.Bind(journal, port);
        foreach (int count in new[] { 0, 2 })
        {
            Throws<InvalidOperationException>(() => owner.Execute("A", 0, count));
            Throws<InvalidOperationException>(() => owner.ExecuteAsync("A", 0, count).GetAwaiter().GetResult());
            Throws<InvalidOperationException>(() => Immutive.StateMachines.Testing.ReplayExplorer.Explore(
                operation, count, port.Contract, port.Contract, [TimeSpan.Zero]));
            Check(log.Count == 0 && port.Calls == 0 && journal.Pending == null &&
                  owner.Current == new ResourceSnapshot<int>(0, 0, null));
        }
        Check(owner.Execute("A", 0, 1).Status == Uncertain && journal.Pending?.Effect == 7 && port.Calls == 1);
    }

    private static void CheckDifferentPolicies()
    {
        var machine = new Transition<int, int, int>(0,
            (s, i) => Decision.Accept(s + i, i), s => s >= 0);
        var policy = new Assumptions(TimeSpan.FromMinutes(1), TimeSpan.Zero, true);
        var first = new Operation<int, int, int>(machine, "count", policy, Guarantee.AtMostOnce);
        var second = new Operation<int, int, int>(machine, "count",
            policy with { RecoveryWithinWindow = false }, Guarantee.AtMostOnce);
        var port = new Port { Calls = 1 };
        List<Entry> log = [];
        using (var journal = new OperationJournal<int, int, int>("counter", 0, log.Add))
        {
            Check(first.Bind(journal, port).Execute("A", 0, 1).Status == Completed);
            Check(second.Bind(journal, port).Execute("B", 1, 2).Status == Completed);
        }
        using var opened = new OperationJournal<int, int, int>("counter", 0, log.Add, log);
        var a = first.Bind(opened, port);
        var b = second.Bind(opened, port);
        Check(a.Resume("A").State == 1 && b.Resume("B").State == 3);
        Check(b.Resume("A").Status == Conflict && a.Resume("B").Status == Conflict);
        Check(a.Execute("A", 0, 2).Status == Conflict && b.Execute("B", 0, 2).Status == Conflict);
        Check(port.Calls == 3 && log.Count == 4);
    }

    private static void Check(bool result)
    {
        if (!result) throw new InvalidOperationException("Unexpected resolution");
    }

    private static void Throws<T>(Action run) where T : Exception
    {
        try { run(); }
        catch (T) { return; }
        throw new InvalidOperationException($"Expected {typeof(T).Name}");
    }

    private sealed class Port : IReceiver<int>
    {
        public int Calls;
        public ReceiverContract Contract => new(ReplaySafety.Deduplicated, TimeSpan.FromHours(1));
        public EffectOutcome Apply(RequestKey key, int effect, CancellationToken token) =>
            ++Calls == 1 ? EffectOutcome.Unknown : EffectOutcome.Confirmed;
        public ValueTask<EffectOutcome> ApplyAsync(RequestKey key, int effect, CancellationToken token) =>
            new(Apply(key, effect, token));
    }
}
