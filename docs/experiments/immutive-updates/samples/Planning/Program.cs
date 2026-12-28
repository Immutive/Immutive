using Demo;

if (args.Contains("--test"))
{
    Checks.Run();
    RowComparison.Run();
    return;
}
var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();
var store = new PlanStore();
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

    internal sealed class PlanStore
    {
        private readonly object gate = new();
        private Plan current = Plan.Sample();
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
                    draft = GridDraft.Read(request.Changes);
                }
                catch (ArgumentException ex) { return new(false, false, [new(0,0,"plan",ex.Message)], null); }

                if (!commit)
                {
                    var problems = current.Check(draft);
                    return new(problems.Count == 0, false, problems, null);
                }
                var next = current.TryCommit(draft, out var errors);
                if (next is null) return new(false, false, errors, null);
                if (!ReferenceEquals(current, next)) { current = next; version++; }
                return new(true, false, [], Project());
            }
        }
    }
}
