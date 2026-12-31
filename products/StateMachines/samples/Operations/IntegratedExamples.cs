using Immutive.StateMachines;
using Immutive.StateMachines.Recovery;

namespace Operations;

internal static class IntegratedExamples
{
    public static readonly Assumptions Bounds =
        new(TimeSpan.FromHours(1), TimeSpan.FromMinutes(1), RecoveryWithinWindow: true);

    public static async Task RunAsync<S, I, E>(string resource, Operation<S, I, E> operation,
        I input, I invalid, string reason, ReplaySafety safety, bool loseReply,
        S expected, E effect, int calls, int writes)
        where S : notnull where I : notnull where E : notnull
    {
        foreach (bool useAsync in new[] { false, true })
        {
            // One resource, one owner. In a real application this log needs durable atomic appends.
            var initial = operation.Transition.Initial;
            var log = new List<JournalEntry<S, I, E>>();
            var endpoint = new SimulatedEndpoint<E>(safety, loseReply);
            var receiver = new Receiver<E>(resource, endpoint);
            BoundOperation<S, I, E> Open() =>
                operation.Bind(new OperationJournal<S, I, E>(resource, initial, log.Add, log), receiver);
            var runner = Open();

            if (runner.Analysis.CompletionSupported != (safety != ReplaySafety.None))
                throw new InvalidOperationException($"Unexpected guarantee for {resource}");

            var rejected = useAsync ? await runner.ExecuteAsync("bad", 0, invalid)
                                    : runner.Execute("bad", 0, invalid);
            if (rejected.Status != ExecutionStatus.Rejected || rejected.Error != reason ||
                !Equals(rejected.State, initial) || log.Count != 0 || endpoint.Calls != 0)
                throw new InvalidOperationException($"Unexpected rejection for {resource}");

            var first = useAsync ? await AwaitDispatch(resume: false)
                                 : runner.Execute("job", 0, input);
            if (first.Status != (loseReply ? ExecutionStatus.Uncertain : ExecutionStatus.Completed) ||
                !Equals(first.State, loseReply ? initial : expected))
                throw new InvalidOperationException($"Unexpected first attempt for {resource}");

            // Rebuild the journal from the same log before recovering an ambiguous attempt.
            runner = Open();
            var final = first;
            if (first.Status == ExecutionStatus.Uncertain)
            {
                if (runner.Execute("next", 0, input).Status != ExecutionStatus.Busy)
                    throw new InvalidOperationException($"Admitted a second request for {resource}");
                if (!useAsync) final = runner.Resume("job");
                else if (safety == ReplaySafety.None) final = await runner.ResumeAsync("job");
                else final = await AwaitDispatch(resume: true);
            }

            var duplicate = useAsync ? await runner.ExecuteAsync("job", 0, input)
                                     : runner.Execute("job", 0, input);
            bool completed = !loseReply || safety != ReplaySafety.None;
            if (final.Status != (completed ? ExecutionStatus.Completed : ExecutionStatus.NeedsReview) ||
                !Equals(final.State, completed ? expected : initial) ||
                duplicate.Status != final.Status || !Equals(duplicate.State, final.State) ||
                runner.Current != new ResourceSnapshot<S>(completed ? 1 : 0, final.State, completed ? null : "job") ||
                endpoint.Calls != calls || endpoint.Writes != writes || !Equals(endpoint.Read("job"), effect) ||
                log.Count != 2 || log[0].Status != ExecutionStatus.Uncertain || log[1].Status != final.Status)
                throw new InvalidOperationException($"Different recovery for {resource}");

            // Hold each asynchronous attempt in flight until the caller observes the pending ID.
            async Task<Execution<S>> AwaitDispatch(bool resume)
            {
                var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                receiver.WaitFor = release.Task;
                var attempt = resume ? runner.ResumeAsync("job") : runner.ExecuteAsync("job", 0, input);
                if (attempt.IsCompleted || runner.Current.PendingRequestId != "job" ||
                    runner.Execute("other", 0, input).Status != ExecutionStatus.Busy)
                    throw new InvalidOperationException($"Unexpected async admission for {resource}");
                release.SetResult();
                return await attempt;
            }
        }
    }

    // Exercise the same reconciliation procedure with each business rule and its actual value types.
    public static void ReconcileFromFile<S, I, E>(string resource, Operation<S, I, E> operation,
        I input, S expected, E effect)
        where S : notnull where I : notnull where E : notnull
    {
        const string id = "job";
        var folder = Directory.CreateTempSubdirectory();
        var path = Path.Combine(folder.FullName, "journal");
        var initial = operation.Transition.Initial;
        var endpoint = new SimulatedEndpoint<E>(ReplaySafety.None, loseFirstReply: true);
        var receiver = new Receiver<E>(resource, endpoint);
        try
        {
            using (var journal = OperationJournal<S, I, E>.CreateFile(path, resource, initial))
            {
                if (operation.Bind(journal, receiver).Execute(id, 0, input).Status != ExecutionStatus.Uncertain)
                    throw new InvalidOperationException("Expected a lost reply.");
            }

            ResolutionEvidence proof;
            using (var restored = OperationJournal<S, I, E>.OpenFile(path, resource, initial))
            {
                var app = operation.Bind(restored, receiver);
                if (restored.Pending is not { } plan || !Equals(plan.Input, input) ||
                    app.RequestReview(plan.Key, plan.Version).Status != ExecutionStatus.NeedsReview)
                    throw new InvalidOperationException("Could not freeze the original request.");

                // This synchronous simulator has no delayed messages. An actual receiver must also
                // establish that no harmful effect can follow the observed one.
                if (endpoint.Writes != 1 || !Equals(endpoint.Read(plan.Key.RequestId), plan.Effect) ||
                    !Equals(plan.Effect, effect)) throw new InvalidOperationException("Receipt mismatch.");
                proof = new(plan.Key, plan.Version, Resolution.Applied, resource + "/receipt/" + id);
                if (app.Resolve(proof).Status != ExecutionStatus.Completed)
                    throw new InvalidOperationException("Resolution failed.");
            }

            using var final = OperationJournal<S, I, E>.OpenFile(path, resource, initial);
            var runner = operation.Bind(final, receiver);
            if (final.Pending != null || final.FindResolution(id) != proof ||
                runner.Current != new ResourceSnapshot<S>(1, expected, null) ||
                runner.Resume(id).Status != ExecutionStatus.Completed || endpoint.Calls != 1)
                throw new InvalidOperationException("Resolution did not survive reopening.");
            Console.WriteLine($"{resource} file review confirmed with one dispatch.");
        }
        finally { folder.Delete(recursive: true); }
    }

    // A separate endpoint per resource lets this adapter reuse the original per-ID simulation.
    private sealed class Receiver<E>(string resource, SimulatedEndpoint<E> endpoint) : IReceiver<E>
        where E : notnull
    {
        public Task? WaitFor { get; set; }
        public ReceiverContract Contract { get; } = new(endpoint.ReplaySafety,
            endpoint.ReplaySafety == ReplaySafety.Deduplicated ? TimeSpan.FromDays(1) : null);

        public EffectOutcome Apply(RequestKey key, E effect, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (key.ResourceId != resource) throw new InvalidOperationException("Wrong destination");
            return endpoint.Apply(key.RequestId, effect);
        }

        public async ValueTask<EffectOutcome> ApplyAsync(RequestKey key, E effect, CancellationToken cancellationToken)
        {
            var signal = WaitFor ?? throw new InvalidOperationException("Unexpected async dispatch");
            WaitFor = null;
            await signal.WaitAsync(cancellationToken);
            return Apply(key, effect, cancellationToken);
        }
    }

    public static void CheckPopulations(Transition<Report.Catalog, Report.Inputs, Report.Publish> report)
    {
        // Same revision, size and counts. Only the authenticated population identity differs.
        Report.Inputs same = new(new(1, 7, 4, 4), new(1, 7, 4, 2));
        var other = same with { Shipped = same.Shipped with { PopulationId = 2 } };
        var plan = report.Step(report.Initial, same);
        var rejected = report.Step(report.Initial, other);
        if (!plan.Accepted || plan.Commands.Single().PaidAndShipped != 2 || rejected.Accepted ||
            rejected.Error != "different populations" || rejected.State != report.Initial)
            throw new InvalidOperationException("Population identity was ignored.");
    }
}

// Each example targets one independent resource. Replacing an order/report with
// the same value is safe here only because this host is its exclusive writer.
internal sealed class SimulatedEndpoint<E>(ReplaySafety safety, bool loseFirstReply)
    where E : notnull
{
    private readonly Dictionary<string, E> applied = new(StringComparer.Ordinal);
    public ReplaySafety ReplaySafety => safety;
    public int Calls { get; private set; }
    public int Writes { get; private set; }
    public E Read(string requestId) => applied[requestId];

    public EffectOutcome Apply(string requestId, E effect)
    {
        Calls++;
        bool duplicate = applied.TryGetValue(requestId, out var previous);
        if (duplicate && !EqualityComparer<E>.Default.Equals(previous, effect))
            throw new InvalidOperationException("The request payload changed.");

        if (!duplicate || safety != ReplaySafety.Deduplicated)
        {
            applied[requestId] = effect;
            Writes++;
        }

        return loseFirstReply && Calls == 1 ? EffectOutcome.Unknown : EffectOutcome.Confirmed;
    }
}
