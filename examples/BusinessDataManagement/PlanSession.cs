namespace BusinessDataManagement;

internal enum PlanStage { Ask, Review, Blocked, Limit, Conflict, Uncertain, Saved, Working }
internal sealed record PlannedLine(int Sku, string Name, int Requested, int Proposed, int Free, int UnitCents);
internal sealed record PlanStep(string Id, string Label, bool Done, bool Active);

// Per circuit. Search is pure. The session owns all observed answers and the
// sole write boundary. The browser can send a token and an answer, never a draft.
public sealed partial class PlanSession
{
    private readonly Store store;
    private readonly Ledger ledger;
    private readonly Draft request;
    private readonly SalesPolicy policy;
    private readonly int limit;
    private readonly List<(Sale Before, string Id, bool? Accepted)> history = [];
    private SaleProblem problem;
    private Sale observed;
    private Operation<Sale>? pending;
    private Operation<Sale>? commit;
    private int writing;
    private readonly bool reusePlan;
    private IReadOnlyList<Operation<Sale>> remaining = [];

    internal PlanSession(Store store, Ledger ledger, Draft request, bool japanese, SalesPolicy policy,
        int limit = 512, bool reusePlan = true)
    {
        this.store = store;
        this.ledger = ledger;
        this.request = request;
        this.policy = policy;
        this.limit = limit;
        this.reusePlan = reusePlan;
        Japanese = japanese;
        problem = Snapshot();
        observed = problem.Initial;
        if (ledger.UnconfirmedCreation) Stop(PlanStage.Uncertain);
        else Replan();
    }

    private SaleProblem Snapshot() => new(store.Catalog, ledger.Current, ledger.Version, request, policy);
    internal bool Japanese { get; }
    internal string Customer => request.Customer;
    internal long Version => Stage == PlanStage.Saved ? ledger.Version : problem.Version;
    internal long Token { get; private set; }
    internal long SavedId { get; private set; }
    internal PlanStage Stage { get; private set; }
    internal bool CanBack => history.Any(x => x.Accepted.HasValue) &&
        Stage is PlanStage.Ask or PlanStage.Review or PlanStage.Blocked or PlanStage.Limit;
    internal long TotalCents { get; private set; }
    internal IReadOnlyList<PlannedLine> Lines { get; private set; } = [];
    internal IReadOnlyList<PlanStep> Steps { get; private set; } = [];
    internal int Expanded { get; private set; }
    internal Draft? Proposal { get; private set; }

    private void Stop(PlanStage stage)
    {
        Stage = stage;
        remaining = [];
        pending = commit = null;
        Proposal = null;
        TotalCents = 0;
        if (stage is PlanStage.Conflict or PlanStage.Uncertain)
        {
            observed = problem.Initial;
            history.Clear();
        }
        Lines = problem.Lines(null, ledger.Current);
        Steps = History().ToArray();
    }

    private void Replan()
    {
        Token++;
        var denied = history.Where(x => x.Accepted == false).Select(x => x.Id).ToHashSet();
        var route = problem.Find(observed, denied, limit);
        Expanded = route.Expanded;
        if (route.Status != SearchStatus.Found)
        {
            Stop(route.Status == SearchStatus.Limit ? PlanStage.Limit : PlanStage.Blocked);
            return;
        }

        Present(route.Steps);
    }

    private void Present(IReadOnlyList<Operation<Sale>> route)
    {
        var steps = History().ToList();
        var preview = observed;
        pending = commit = null;
        for (int i = 0; i < route.Count; i++)
        {
            var op = route[i];
            bool run = pending == null && op.Kind == StepKind.Automatic;
            bool active = pending == null && !run;
            preview = Planner.Apply(preview, op, SaleProblem.Valid);
            if (run)
            {
                history.Add((observed, op.Id, null));
                observed = preview;
            }
            if (active)
            {
                pending = op;
                remaining = route.Skip(i + 1).ToArray();
            }
            if (op.Kind == StepKind.Commit) commit = op;
            steps.Add(new(op.Id, Label(op.Id), run, active));
        }
        // Never promote speculative permission (or a simulated insert) into observed facts.
        if (pending?.Kind is not (StepKind.Question or StepKind.Review) || commit == null)
        {
            Stop(PlanStage.Blocked);
            return;
        }
        Steps = steps;
        Stage = pending.Kind == StepKind.Review ? PlanStage.Review : PlanStage.Ask;
        Lines = problem.Lines(preview, ledger.Current);
        TotalCents = preview.Total!.Value;
        Proposal = Stage == PlanStage.Review ? problem.DraftFor(observed) : null;
    }

    internal void Answer(long token, bool yes)
    {
        if (Stage != PlanStage.Ask || Token != token || pending == null) return;
        history.Add((observed, pending.Id, yes));
        if (yes) observed = Planner.Apply(observed, pending, SaleProblem.Valid);
        if (!yes || !reusePlan) { Replan(); return; }
        // Same snapshot, same restrictions, exactly the predicted answer.
        // A shortest path suffix is still shortest. Recheck every transition
        // and pause at the next question. Never carry it across a revision.
        Token++;
        Expanded = 0;
        Present(remaining);
    }

    internal void Back(long token)
    {
        if (!CanBack || token != Token) return;
        int last = history.FindLastIndex(x => x.Accepted.HasValue);
        observed = history[last].Before;
        history.RemoveRange(last, history.Count - last);
        Replan();
    }

    internal async Task ConfirmAsync(long token)
    {
        if (Interlocked.Exchange(ref writing, 1) != 0) return;
        try
        {
            if (Stage != PlanStage.Review || token != Token || Proposal == null ||
                pending?.Kind != StepKind.Review || commit?.Kind != StepKind.Commit) return;
            Token++;
            Stage = PlanStage.Working;
            if (ledger.Version != problem.Version) { Stop(PlanStage.Conflict); return; }
            var approved = Planner.Apply(observed, pending, SaleProblem.Valid);
            var expected = Planner.Apply(approved, commit, SaleProblem.Valid);
            if (!OrderDefinition.Goal(expected, policy) || !problem.CanBook(approved) ||
                problem.Price(approved) != TotalCents || !problem.DraftFor(approved).Lines.SequenceEqual(Proposal.Lines))
            {
                Stop(PlanStage.Blocked);
                return;
            }
            if (await ledger.SaveAsync(0, Proposal) != null)
            {
                Stop(ledger.Conflict ? PlanStage.Conflict : PlanStage.Uncertain);
                return;
            }
            observed = expected;
            Stage = PlanStage.Saved;
            SavedId = ledger.Selected;
            Lines = problem.Lines(observed, ledger.Current);
            Steps = Steps.Select(s => s with { Done = true, Active = false }).ToArray();
        }
        finally { Volatile.Write(ref writing, 0); }
    }

    private bool reloadFailed;
    internal async Task ReloadAsync(long token)
    {
        if (Stage != PlanStage.Conflict || token != Token) return;
        Token++;
        Stage = PlanStage.Working;
        reloadFailed = await ledger.ReloadAsync(0) != null;
        if (reloadFailed) { Stop(PlanStage.Conflict); return; }
        problem = Snapshot();
        observed = problem.Initial;
        Replan();
    }
}
