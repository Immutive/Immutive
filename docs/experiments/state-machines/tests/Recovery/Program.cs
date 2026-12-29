using Immutive.StateMachines;
using static Immutive.StateMachines.CheckpointStage;
using static Immutive.StateMachines.ReplaySafety;
using static Port;

if (args.Length != 0)
{
    Restart.Run(args);
    return;
}

// Independent expectations at both sides of every atomic operation.
(string Cut, CheckpointStage? Journal, int External)[] cuts =
[
    ("before Prepared", null, 0), ("after Prepared", Prepared, 0),
    ("before Dispatching", Prepared, 0), ("after Dispatching", Dispatching, 0),
    ("before effect", Dispatching, 0), ("after effect", Dispatching, 1),
    ("before Completed", Dispatching, 1), ("after Completed", Completed, 1)
];

foreach (var mode in new[] { None, Deduplicated, Idempotent })
{
    foreach (var (cut, journal, external) in cuts)
    {
        string label = $"{mode}, {cut}";
        var port = new Port(mode);
        Interrupt(port, cut, () => port.Start().Submit(Key, 8, 3));
        Check(port.Saved?.Stage == journal && port.Writes == external, "Crash facts: " + label);
        var result = port.Start().Resume(Key);
        if (!journal.HasValue)
        {
            NoState(result, ExecutionStatus.NotFound);
            result = port.Start().Submit(Key, 8, 3);
        }

        bool review = mode == None && journal == Dispatching;
        int attempts = external + (review || journal == Completed ? 0 : 1);
        int writes = mode == Deduplicated ? 1 : attempts;
        VerifyTerminal(port, result, review, attempts, writes, journal == null ? 2 : 1, label);
    }

    var dropped = new Port(mode) { DropRequest = true };
    var unanswered = dropped.Start().Submit(Key, 8, 3);
    Check(unanswered.Status == ExecutionStatus.Uncertain && dropped.Writes == 0, "Missing request");
    dropped.DropRequest = false;
    VerifyTerminal(dropped, dropped.Start().Resume(Key), mode == None, mode == None ? 1 : 2,
        mode == None ? 0 : 1, 1, $"Lost request: {mode}");

    var lost = new Port(mode) { LostReplies = 2 };
    var first = lost.Start().Submit(Key, 8, 3);
    Check(first.Status == ExecutionStatus.Uncertain && first.State == 8 && lost.Saved?.Stage == Dispatching,
        $"Lost reply was confirmed: {mode}");
    if (mode != None)
    {
        var second = lost.Start().Submit(Key, 8, 3);
        Check(second.Status == ExecutionStatus.Uncertain && second.State == 8 && lost.Sends == 2,
            $"Second loss: {mode}");
    }
    VerifyTerminal(lost, lost.Start().Resume(Key), mode == None, mode == None ? 1 : 3,
        mode == Idempotent ? 3 : 1, 1, $"Repeated loss: {mode}");
}

foreach (var cut in new[] { "before NeedsReview", "after NeedsReview" })
{
    var port = new Port(None) { LostReplies = 1 };
    port.Start().Submit(Key, 8, 3);
    Interrupt(port, cut, () => port.Start().Resume(Key));
    VerifyTerminal(port, port.Start().Resume(Key), true, 1, 1, 1, cut);
}

Conflicts();
Malformed();
Console.WriteLine("Recovery passed: 26 exception boundaries, repeated lost replies, replay and conflicts.");

static void VerifyTerminal(Port port, Execution<int> result, bool review, int sends,
                           int writes, int decisions, string label)
{
    var expected = review ? ExecutionStatus.NeedsReview : ExecutionStatus.Completed;
    Check(result.Status == expected && result.State == (review ? 8 : 5), "Wrong outcome: " + label);
    var receipt = port.Saved;
    Check(receipt is { RequestId: Key, Definition: "stock/v1", Before: 8, After: 5, Input: 3, Effect: 3 }
        && receipt.Value.Stage == (review ? NeedsReview : Completed), "Wrong receipt: " + label);
    Check(port.Start().Submit(Key, 8, 3).Status == expected && port.Start().Resume(Key).Status == expected,
        "Terminal replay: " + label);
    Check(port.Saved == receipt && port.Sends == sends && port.Writes == writes && port.Decisions == decisions,
        "Unexpected dispatch, write or re-evaluation: " + label);
}

static void Interrupt(Port port, string cut, Action action)
{
    var crash = new IOException("Simulated interruption at " + cut);
    port.OnBoundary = boundary => { if (boundary == cut) throw crash; };
    try
    {
        action();
        throw new InvalidOperationException("Missing or swallowed interruption: " + cut);
    }
    catch (IOException e) when (ReferenceEquals(e, crash)) { }
    finally { port.OnBoundary = null; }
}

static void NoState(Execution<int> result, ExecutionStatus expected)
{
    Check(result.Status == expected && !result.HasState, $"Expected no state: {expected}");
    try { _ = result.State; }
    catch (InvalidOperationException) { return; }
    throw new InvalidOperationException("Exposed a fabricated state");
}

static void Malformed()
{
    var valid = new Checkpoint<int, int, int>("stock/v1", Key, 8, 3, 5, 3, None, Prepared);
    foreach (var bad in new[]
    {
        valid with { RequestId = "wrong" }, valid with { Stage = default },
        valid with { Before = -1 }, valid with { After = -1 },
        valid with { ReplaySafety = (ReplaySafety)99 }
    })
    {
        var port = new Port(bad.ReplaySafety) { Saved = bad };
        NoState(port.Start().Resume(Key), ExecutionStatus.Conflict);
        Check(port.Decisions == 0 && port.Sends == 0 && port.Saved == bad, "Used invalid journal");
    }
    var unsupported = new Port((ReplaySafety)99);
    NoState(unsupported.Start().Submit(Key, 8, 3), ExecutionStatus.Conflict);
    Check(unsupported.Saved == null && unsupported.Sends == 0, "Used unknown replay policy");

    var unconfirmed = new Port(None) { Success = (EffectOutcome)99 };
    var result = unconfirmed.Start().Submit(Key, 8, 3);
    Check(result.Status == ExecutionStatus.Uncertain && result.State == 8, "Unknown outcome committed");
    VerifyTerminal(unconfirmed, unconfirmed.Start().Resume(Key), true, 1, 1, 1, "Unknown outcome");
}

static void Conflicts()
{
    var port = new Port(None);
    var invalid = port.Start().Submit(Key, -1, 3);
    Check(invalid.Status == ExecutionStatus.Rejected && invalid.State == -1 && port.Decisions == 0
        && port.Saved == null && port.Sends == 0, "Invalid source reached the rule or port");
    var rejected = port.Start().Submit(Key, 8, 9);
    Check(rejected.Status == ExecutionStatus.Rejected && rejected.State == 8 && rejected.Error == "invalid quantity"
        && port.Saved == null && port.Sends == 0, "Rejected request changed storage or reason");
    Interrupt(port, "after Prepared", () => port.Start().Submit(Key, 8, 3));
    var ready = port.Saved;
    var count = port.Decisions;
    Check(port.Start().Submit(Key, 8, 4).Status == ExecutionStatus.Conflict, "Changed input");
    Check(port.Start().Submit(Key, 7, 3).Status == ExecutionStatus.Conflict, "Changed source state");
    Check(port.Start("stock/v2").Resume(Key).Status == ExecutionStatus.Conflict, "Definition mismatch");
    port.ReplaySafety = Deduplicated;
    Check(port.Start().Resume(Key).Status == ExecutionStatus.Conflict, "Changed replay policy");
    Check(port.Saved == ready && port.Sends == 0 && port.Decisions == count, "Conflict changed work");

    port.ReplaySafety = None;
    Check(port.Start().Resume(Key).Status == ExecutionStatus.Completed, "Expected completion");
    port.StaleRead = ready;
    Check(port.Start().Resume(Key).Status == ExecutionStatus.Conflict && port.Sends == 1,
        "Stale Prepared snapshot dispatched twice");

    var review = new Port(None) { Deny = NeedsReview, LostReplies = 1 };
    review.Start().Submit(Key, 8, 3);
    Check(review.Start().Resume(Key).Status == ExecutionStatus.Conflict
        && review.Saved?.Stage == Dispatching && review.Sends == 1, "Ignored failed review save");
    review.Deny = null;
    Check(review.Start().Resume(Key).Status == ExecutionStatus.NeedsReview && review.Sends == 1,
        "Failed review save led to a duplicate");

    foreach (var stage in new[] { Prepared, Dispatching, Completed })
    {
        var race = new Port(None) { Deny = stage };
        var result = race.Start().Submit(Key, 8, 3);
        Check(result.Status == ExecutionStatus.Conflict && race.Sends == (stage == Completed ? 1 : 0),
            "Ignored failed compare and set: " + stage);
        if (stage == Completed)
            Check(race.Start().Resume(Key).Status == ExecutionStatus.NeedsReview && race.Sends == 1,
                "Failed final commit led to a duplicate");
    }
}

static void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}
