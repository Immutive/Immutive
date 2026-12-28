using Demo;

if (args.Contains("--compare-compact"))
{
    CompactComparison.Run();
    return;
}
if (args.Contains("--compare-compact-snapshot"))
{
    Demo.Structural.SnapshotComparison.Run();
    return;
}
if (args.Contains("--compare-derived"))
{
    Demo.Structural.Comparison.Run();
    return;
}
if (args.Contains("--compare-derived-grid"))
{
    ParentComparison.Run(derived: true);
    return;
}
if (args.Contains("--compare-parent"))
{
    ParentComparison.Run();
    return;
}
if (args.Contains("--compare-delta"))
{
    DeltaComparison.Run();
    return;
}
if (args.Contains("--compare-grid"))
{
    GridComparison.Run();
    return;
}
if (args.Contains("--test"))
{
    Demo.Structural.Checks.Run();
    CompactChecks.Run();
    Demo.Structural.Comparison.CompareAccessors();
    Checks.Run();
    RowComparison.Run();
    return;
}
var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();
var store = new PlanStore(builder.Configuration.GetValue<bool>("RowIndex"),
    builder.Configuration.GetValue<int?>("JobsPerTeam") is int count ? Plan.ForComparison(count) : null,
    builder.Configuration.GetValue<ValidationMode>("Validation"));
app.UseDefaultFiles();
app.UseStaticFiles();
app.MapGet("/api/plan", () => store.Read());
app.MapPost("/api/check", (Request change) => store.Submit(change, false));
app.MapPost("/api/commit", (Request change) => store.Submit(change, true));
app.Run();

namespace Demo
{
    internal sealed record ViewRow(int Team, string TeamName, int Job, string JobName, int Start, int End,
        int Workers, int Limit);
    internal sealed record GridView(long Version, int Close, ViewRow[] Rows);
    internal sealed record Response(bool Ok, bool Conflict, List<Problem> Errors, GridView? Plan);

    internal sealed class PlanStore(bool useIndex = false, Plan? initial = null,
        ValidationMode validation = ValidationMode.Scan)
    {
        private readonly object gate = new();
        private Plan current = initial ?? Plan.Sample();
        private Dictionary<TeamId, RowIndex<JobId, Job>>? indexes;
        private PlanTotals? totals;
        private long version = 1;
        private GridView Project() => new(version, current.Close,
            (from team in current.Teams from job in team.Jobs
             let values = JobChanges.Values(job)
             select new ViewRow(team.Id, team.Name, job.Id, job.Name, values.Start, values.End,
                 values.Workers, team.Limit)).ToArray());

        public GridView Read() { lock (gate) return Project(); }

        public Response Submit(Request request, bool commit)
        {
            lock (gate)
            {
                if (request.Version != version) return new(false, true, [], null);
                GridDraft draft;
                try
                {
                    if (request.Changes is null) throw new ArgumentException("変更内容がありません。");
                    // Only real teams can own an index. Never retain edits, input text or
                    // an index for a user-supplied unknown team. Access is serialized by gate.
                    if (useIndex || validation != ValidationMode.Scan)
                        indexes ??= current.Teams.ToDictionary(t => new TeamId(t.Id),
                            _ => new RowIndex<JobId, Job>(GridDraft.Identify));
                    if (validation != ValidationMode.Scan)
                        totals ??= new PlanTotals(current, validation);
                    draft = GridDraft.Read(request.Changes, indexes);
                }
                catch (ArgumentException ex) { return new(false, false, [new(0,0,"plan",ex.Message)], null); }

                if (!commit)
                {
                    var problems = current.Check(draft, totals);
                    return new(problems.Count == 0, false, problems, null);
                }
                var next = current.TryCommit(draft, out var errors, totals);
                if (next is null) return new(false, false, errors, null);
                if (!ReferenceEquals(current, next))
                {
                    current = next;
                    version++;
                    indexes = null;
                    totals = totals?.ForNextVersion(next);
                }
                return new(true, false, [], Project());
            }
        }
    }
}
