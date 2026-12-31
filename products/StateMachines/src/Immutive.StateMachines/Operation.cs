namespace Immutive.StateMachines.Recovery;

/// <summary>Attach recovery requirements to a transition without repeating its three types.</summary>
public static class OperationExtensions
{
    /// <summary>Every acceptance must issue one command. No journal is opened and no command is sent.</summary>
    public static Operation<TState, TEvent, TCommand> AsOperation<TState, TEvent, TCommand>(
        this Transition<TState, TEvent, TCommand> transition, string definition,
        Assumptions assumptions = default, Guarantee guarantee = Guarantee.AtMostOnce)
        where TState : notnull where TEvent : notnull where TCommand : notnull =>
        new(transition, definition, assumptions, guarantee);
}

/// <summary>One reusable business rule and the conditions under which a lost reply can be retried.</summary>
public sealed class Operation<TState, TInput, TEffect>
    where TState : notnull where TInput : notnull where TEffect : notnull
{
    /// <summary>Define the operation once. Change the definition when rules, encodings or receiver identity change.
    /// Each acceptance must have exactly one command or execution throws before recording or sending.
    /// The default requires at most one application and stops for review after a lost reply.</summary>
    public Operation(Transition<TState, TInput, TEffect> transition, string definition,
        Assumptions assumptions = default, Guarantee guarantee = Guarantee.AtMostOnce)
    {
        ArgumentNullException.ThrowIfNull(transition);
        ArgumentException.ThrowIfNullOrWhiteSpace(definition);
        assumptions.Validate(guarantee);
        Transition = transition;
        Definition = definition;
        Assumptions = assumptions;
        Guarantee = guarantee;
    }

    /// <summary>The pure rule. Each acceptance must emit exactly one command.</summary>
    public Transition<TState, TInput, TEffect> Transition { get; }
    // Durable requests own one effect and one receipt. Reject an invalid definition
    // before preparing any entry, including in a group or replay simulation.
    internal StepResult<TState, TEffect> Plan(TState state, TInput input)
    {
        var plan = Transition.Step(state, input);
        if (plan.Accepted && plan.Commands.Length != 1)
            throw new InvalidOperationException("Operation requires exactly one command per accepted event.");
        return plan;
    }

    /// <summary>Identity of the rule and its external meaning.</summary>
    public string Definition { get; }
    /// <summary>Recovery and delay bounds supplied by the host.</summary>
    public Assumptions Assumptions { get; }
    /// <summary>Required observable effect semantics.</summary>
    public Guarantee Guarantee { get; }
    /// <summary>Derive the retention requirement and compare the endpoint's promise.</summary>
    public ContractAnalysis Analyze(ReceiverContract receiver) => Assumptions.Analyze(Guarantee, receiver);

    /// <summary>Bind to a single-owned resource. The clock must not underreport elapsed time across restarts.
    /// Missing guarantees restrict retries. Require automatic completion to reject insufficient
    /// contracts at binding. This check still relies on the declared environmental assumptions.</summary>
    public BoundOperation<TState, TInput, TEffect> Bind(OperationJournal<TState, TInput, TEffect> journal,
        IReceiver<TEffect> receiver, TimeProvider? clock = null, bool requireAutomaticCompletion = false)
    {
        var runner = new BoundOperation<TState, TInput, TEffect>(this, journal, receiver, clock ?? TimeProvider.System);
        if (requireAutomaticCompletion && !runner.Analysis.CompletionSupported)
            throw new InvalidOperationException(runner.Analysis.Limitation);
        return runner;
    }
}

/// <summary>A single-resource executor. Each call makes at most one attempt.
/// Use Current for the latest state. Historical results belong to the requested ID only.</summary>
public sealed partial class BoundOperation<TState, TInput, TEffect>
    where TState : notnull where TInput : notnull where TEffect : notnull
{
    private readonly Operation<TState, TInput, TEffect> operation;
    private readonly OperationJournal<TState, TInput, TEffect> journal;
    private readonly IReceiver<TEffect> receiver;
    private readonly TimeProvider clock;
    private readonly ReceiverContract contract;

    internal BoundOperation(Operation<TState, TInput, TEffect> operation,
        OperationJournal<TState, TInput, TEffect> journal, IReceiver<TEffect> receiver, TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(journal);
        ArgumentNullException.ThrowIfNull(receiver);
        this.operation = operation;
        this.journal = journal;
        this.receiver = receiver;
        this.clock = clock;
        contract = receiver.Contract;
        contract.Validate();
        if (!operation.Transition.Valid(journal.Current.State))
            throw new ArgumentException("Invalid journal state.", nameof(journal));
    }

    /// <summary>Checks the declared guarantees. A declaration cannot prove physical behavior.</summary>
    public ContractAnalysis Analysis => new(operation.Assumptions, operation.Guarantee, contract);
    /// <summary>Latest committed value, version and outstanding request ID, if any.</summary>
    public ResourceSnapshot<TState> Current => journal.Current;

    /// <summary>Propose a change at a specific source version, or retrieve a matching request.</summary>
    public Execution<TState> Execute(string requestId, long expectedVersion, TInput input,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        return Run(requestId, expectedVersion, input, cancellationToken);
    }

    /// <summary>Resume an existing request without re-evaluating its decision.</summary>
    public Execution<TState> Resume(string requestId, CancellationToken cancellationToken = default) =>
        Run(requestId, null, default!, cancellationToken);

    /// <summary>Execute using the asynchronous receiver. Journal writes are synchronous.</summary>
    public ValueTask<Execution<TState>> ExecuteAsync(string requestId, long expectedVersion, TInput input,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        return RunAsync(requestId, expectedVersion, input, cancellationToken);
    }

    /// <summary>Resume using the asynchronous receiver. A cancellation after dispatch is ambiguous.</summary>
    public ValueTask<Execution<TState>> ResumeAsync(string requestId, CancellationToken cancellationToken = default) =>
        RunAsync(requestId, null, default!, cancellationToken);

    private Execution<TState> Run(string id, long? version, TInput input, CancellationToken token)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        token.ThrowIfCancellationRequested();
        if (!journal.Enter()) return Busy();
        try
        {
            if (!Prepare(id, version, input, out var entry, out var result)) return result;
            return Finish(entry, receiver.Apply(entry.Key, entry.Effect, token));
        }
        finally { journal.Exit(); }
    }

    private async ValueTask<Execution<TState>> RunAsync(string id, long? version, TInput input, CancellationToken token)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        token.ThrowIfCancellationRequested();
        if (!journal.Enter()) return Busy();
        try
        {
            if (!Prepare(id, version, input, out var entry, out var result)) return result;
            var outcome = await receiver.ApplyAsync(entry.Key, entry.Effect, token).ConfigureAwait(false);
            return Finish(entry, outcome);
        }
        finally { journal.Exit(); }
    }

    // The group already owns the writer. A singleton needs the same duplicate policy
    // as a larger ready set, without staging two collections of length one.
    internal Execution<TState> SubmitOne(Submission<TInput> request)
    {
        if (!Prepare(request.RequestId, request.ExpectedVersion, request.Input,
            out var entry, out var result, batch: true)) return result;
        journal.Save(entry);
        if (contract != receiver.Contract) return result;
        return Finish(entry, receiver.Apply(entry.Key, entry.Effect, default));
    }

    private static Execution<TState> Busy() =>
        new(ExecutionStatus.Busy, default!, "This resource has unfinished work.");

    // Exactly one writer holds the journal through the effect and final append, even over await.
    // A null expected version means recovery only. Never start work from a missing receipt.
    internal bool Prepare(string id, long? version, TInput input, out JournalEntry<TState, TInput, TEffect> entry,
        out Execution<TState> result, bool batch = false)
    {
        result = new(ExecutionStatus.Conflict, default!, "Incompatible definition, endpoint, input or version.");
        entry = default;
        if (contract != receiver.Contract) return false;
        var current = journal.Source;
        if (current.PendingRequestId == id)
        {
            entry = journal.Outstanding;
            if (!Matches(entry) ||
                (version.HasValue && (version.Value != entry.Version ||
                    !EqualityComparer<TInput>.Default.Equals(input, entry.Input)))) return false;
            if (batch)
            {
                // A duplicate in a ready set is an observation, never a queued retry.
                result = new(entry.Status, entry.Before);
                return false;
            }
            if (entry.Status == ExecutionStatus.Uncertain)
            {
                if (Analysis.CanReplay(clock.GetUtcNow() - entry.Started)) return contract == receiver.Contract;
                journal.Save(entry with { Status = ExecutionStatus.NeedsReview });
            }
            result = new(ExecutionStatus.NeedsReview, entry.Before, "Automatic replay is unsafe or expired.");
            return false;
        }

        if (journal.FindClosed(id, out var closed))
        {
            if (Matches(closed) && (!version.HasValue || (version.Value == closed.Version &&
                EqualityComparer<TInput>.Default.Equals(input, closed.Input)))) result = closed.Receipt;
            return false;
        }
        if (!version.HasValue)
        {
            result = new(ExecutionStatus.NotFound, default!, "No such request.");
            return false;
        }
        if (current.PendingRequestId != null)
        {
            result = Busy();
            return false;
        }
        if (current.Version != version.Value || current.Version == long.MaxValue) return false;
        var plan = operation.Plan(current.State, input);
        if (!plan.Accepted)
        {
            result = new(ExecutionStatus.Rejected, current.State, plan.Error);
            return false;
        }
        entry = new(new(journal.ResourceId, id), operation.Definition, current.Version, current.State,
            input, plan.State, plan.Commands[0], operation.Assumptions, operation.Guarantee, contract,
            clock.GetUtcNow(), ExecutionStatus.Uncertain);
        if (batch) return true;
        journal.Save(entry);
        // User callbacks (clock, rule, append) run between admission and dispatch.
        // A visible change leaves the recorded plan pending for reconciliation.
        return contract == receiver.Contract;
    }

    private Execution<TState> Finish(in JournalEntry<TState, TInput, TEffect> entry, EffectOutcome outcome)
    {
        // Confirmation wins even if cancellation arrives after the receiver commits.
        if (outcome != EffectOutcome.Confirmed) return new(ExecutionStatus.Uncertain, entry.Before);
        journal.Save(entry with { Status = ExecutionStatus.Completed });
        return new(ExecutionStatus.Completed, entry.After);
    }
}
