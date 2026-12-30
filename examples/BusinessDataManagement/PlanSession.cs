namespace BusinessDataManagement;

internal enum PlanStage { Ask, Review, Blocked, Limit, Conflict, Uncertain, Saved, Working }
internal sealed record PlannedLine(int Sku, string Name, int Requested, int Proposed, int Free, int UnitCents);
internal sealed record PlanStep(string Id, string Label, bool Done, bool Active);

// A Blazor circuit owns the event tokens and the only SQLite write boundary.
public sealed partial class PlanSession
{
    private readonly Store store;
    private readonly Ledger ledger;
    private readonly Draft request;
    private readonly SalesPolicy policy;
    private readonly int limit;
    private readonly bool reusePlan;
    private SaleProblem problem;
    private Interview<Offer, Quote>? interview;
    private int writing;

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
        if (ledger.UnconfirmedCreation) Stop(PlanStage.Uncertain);
        else Present();
    }

    private SaleProblem Snapshot() => new(store.Catalog, ledger.Current, ledger.Version, request, policy);
    internal bool Japanese { get; }
    internal string Customer => request.Customer;
    internal long Version => Stage == PlanStage.Saved ? ledger.Version : problem.Version;
    internal long Token { get; private set; }
    internal long SavedId { get; private set; }
    internal PlanStage Stage { get; private set; }
    internal bool CanBack => interview?.CanBack == true &&
        Stage is PlanStage.Ask or PlanStage.Review or PlanStage.Blocked or PlanStage.Limit;
    internal long TotalCents { get; private set; }
    internal IReadOnlyList<PlannedLine> Lines { get; private set; } = [];
    internal IReadOnlyList<PlanStep> Steps { get; private set; } = [];
    internal int Expanded => interview?.Expanded ?? 0;
    internal Draft? Proposal { get; private set; }

    private void Stop(PlanStage stage)
    {
        Stage = stage;
        interview = null;
        Proposal = null;
        TotalCents = 0;
        Lines = problem.Lines(null, ledger.Current);
        Steps = [];
    }

    private void Present()
    {
        Token++;
        interview ??= new(problem.Derive(), limit, reusePlan);
        Stage = interview.Status switch
        {
            SearchStatus.Limit => PlanStage.Limit,
            SearchStatus.Unreachable => PlanStage.Blocked,
            _ => interview.Ready ? PlanStage.Review : PlanStage.Ask
        };
        var preview = interview.Preview;
        Steps = interview.Steps.Select(DescribeStep).ToArray();
        Lines = problem.Lines(preview, ledger.Current);
        TotalCents = preview?.Document?.Total ?? 0;
        Proposal = interview.Ready ? problem.DraftFor(preview!) : null;
    }

    internal void Answer(long token, bool yes)
    {
        if (Stage != PlanStage.Ask || Token != token) return;
        interview!.Answer(yes);
        Present();
    }

    internal void Back(long token)
    {
        if (!CanBack || token != Token) return;
        interview!.Back();
        Present();
    }

    internal async Task ConfirmAsync(long token)
    {
        if (Interlocked.Exchange(ref writing, 1) != 0) return;
        try
        {
            if (Stage != PlanStage.Review || token != Token || Proposal == null) return;
            Token++;
            Stage = PlanStage.Working;
            if (ledger.Version != problem.Version) { Stop(PlanStage.Conflict); return; }
            if (interview!.Confirm() is not { } agreed || !problem.CanBook(agreed) ||
                problem.Price(agreed) != TotalCents || !problem.DraftFor(agreed).Lines.SequenceEqual(Proposal.Lines))
            {
                Stop(PlanStage.Blocked);
                return;
            }
            if (await ledger.SaveAsync(0, Proposal) != null)
            {
                Stop(ledger.Conflict ? PlanStage.Conflict : PlanStage.Uncertain);
                return;
            }
            Stage = PlanStage.Saved;
            SavedId = ledger.Selected;
            Lines = problem.Lines(agreed, ledger.Current);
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
        Present();
    }
}
