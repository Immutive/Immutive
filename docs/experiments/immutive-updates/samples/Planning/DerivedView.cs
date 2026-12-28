using View = Demo.Structural;
using Snapshot = Demo.Structural.ValidationTree<Demo.Structural.Plan, Demo.Structural.Team,
    Demo.Structural.Job, Demo.Structural.Rules.Shape>;

namespace Demo;

internal sealed partial class PlanTotals
{
    private DerivedView? view;

    private bool TryDerived(GridDraft draft, int close, List<Problem> errors)
    {
        view ??= new DerivedView(source);
        return view.Check(draft, close, errors, mode == ValidationMode.Derived);
    }
}

// A bridge from the existing ID-based, text-editing grid to the immutable numeric
// input. Every preview branches from the committed version, never a previous draft.
internal sealed class DerivedView
{
    private readonly Plan source;
    private readonly Dictionary<TeamId, int> positions;
    private readonly View.Plan input;
    private readonly Snapshot snapshot;

    internal DerivedView(Plan source)
    {
        this.source = source;
        positions = new(source.Teams.Length);
        input = new(source.Close, Shared<View.Team>.Create(source.Teams.Length, i =>
        {
            var team = source.Teams[i];
            positions.Add(new(team.Id), i);
            return Read(team);
        }));
        snapshot = View.Rules.Capture(input);
    }

    private static View.Team Read(Team team) => new(team.Id, team.Limit,
        Shared<View.Job>.Create(team.Jobs.Length, j =>
        {
            var job = team.Jobs[j];
            return new(job.Id, job.Workers, job.Window.End, 0);
        }));

    // Committed plan edits in this grid preserve team identity and order.
    // Re-read any replaced array only after its factories and all checks passed.
    internal DerivedView(Plan next, DerivedView prior)
    {
        source = next;
        positions = prior.positions;
        var teams = prior.input.Teams;
        for (int i = 0; i < next.Teams.Length; i++)
        {
            var team = next.Teams[i];
            var old = prior.source.Teams[i];
            if (old.Jobs != team.Jobs) teams = teams.SetItem(i, Read(team));
            else if (old.Limit != team.Limit) teams = teams.SetItem(i, teams[i] with { Limit = team.Limit });
        }
        input = new(next.Close, teams);
        snapshot = prior.snapshot.Update(input);
    }

    internal bool Check(GridDraft draft, int close, List<Problem> errors, bool sparse)
    {
        var teams = input.Teams;
        // Keep temporary stack usage at most 2 KiB. Larger batches build a new
        // structural snapshot, as do callers with no known edit positions.
        int size = sparse ? draft.EditCount : 0;
        sparse &= size <= 128;
        Span<Snapshot.Edit> edits = stackalloc Snapshot.Edit[sparse ? size : 0];
        int count = 0;
        var touched = draft.ReadTeams();
        while (touched.MoveNext())
        {
            var id = touched.Current;
            if (!positions.TryGetValue(id, out int i)) return false;
            var team = source.Teams[i];
            if (draft.Limit(team) is not int limit || limit is < 1 or > 99) return false;
            var owner = teams[i];
            var jobs = owner.Jobs;
            if (sparse && limit != team.Limit)
                edits[count++] = new(i, owner with { Limit = limit });
            if (draft.Jobs(id) is { } batch)
            {
                var reader = batch.ReadChanges(team.Jobs);
                while (reader.MoveNext())
                {
                    var (original, edit) = reader.Current;
                    if (original == null || reader.SourceIndex is not int j) return false;
                    int workers = edit.GetWorkers(original), end = edit.GetEnd(original);
                    // The original rules suppress certain parent diagnostics for invalid fields.
                    if (workers is < 1 or > 99 || end is < 0 or > 60) return false;
                    if (workers == original.Workers && end == original.Window.End) continue;
                    var job = new View.Job(original.Id, workers, end, 0);
                    if (sparse) edits[count++] = new(i, j, job);
                    else jobs = jobs.SetItem(j, job);
                }
            }
            if (!sparse && (limit != team.Limit || jobs != owner.Jobs))
                teams = teams.SetItem(i, new(team.Id, limit, jobs));
        }
        var candidate = snapshot.Update(new(close, teams));
        if (!candidate.Valid || count > 0)
        {
            var sink = new GridSink(source, errors);
            candidate.Report(ref sink, edits[..count]);
        }
        return true;
    }

    private readonly struct GridSink(Plan plan, List<Problem> errors) : View.ISink
    {
        public void Late(int team, int job, int end, int close)
        {
            var owner = plan.Teams[team];
            PlanRules.ReportEnd(owner, owner.Jobs[job], end, close, errors);
        }

        public void Over(int team, long sum, int limit) => PlanRules.ReportLimit(plan.Teams[team], sum, limit, errors);
    }
}
