using Snapshot = Demo.Structural.ValidationTree<Demo.Structural.Plan, Demo.Structural.Team,
    Demo.Structural.Job, Demo.Structural.Rules.Shape>;

namespace Demo.Structural;

internal static class Checks
{
    // A null job denotes capacity. All other coordinates are positions, not IDs.
    private readonly record struct Issue(int Team, int? Job, long Value, int Bound);
    private readonly struct Sink(List<Issue> issues) : ISink
    {
        public void Late(int team, int job, int end, int close) => issues.Add(new(team, job, end, close));
        public void Over(int team, long sum, int limit) => issues.Add(new(team, null, sum, limit));
    }

    public static void Run()
    {
        var plan = new Plan(10, Shared<Team>.Create(35, t => new Team(100 + t, 67,
            Shared<Job>.Create(67, j => new Job(1000 + j, 1, 10, 0)))));
        var snapshot = Rules.Capture(plan);
        var compact = Rules.CaptureCompact(plan);
        int checks = 0;

        void Verify()
        {
            var expected = new List<Issue>();
            for (int t = 0; t < plan.Teams.Count; t++)
            {
                var team = plan.Teams[t];
                long total = 0;
                for (int j = 0; j < team.Jobs.Count; j++)
                {
                    var job = team.Jobs[j];
                    total += job.Workers;
                    if (job.End > plan.Close) expected.Add(new(t, j, job.End, plan.Close));
                }
                if (total > team.Limit) expected.Add(new(t, null, total, team.Limit));
            }

            var actual = new List<Issue>();
            var sink = new Sink(actual);
            snapshot.Report(ref sink);
            bool valid = Rules.Capacity(plan) & Rules.Closing(plan);
            if (valid != (expected.Count == 0) || snapshot.Valid != valid || !actual.SequenceEqual(expected))
                throw new InvalidOperationException($"Structural check {checks}: expected valid={valid}, " +
                    $"{expected.Count} issues, got valid={snapshot.Valid}, {actual.Count} issues.");
            actual.Clear();
            compact.Report(ref sink);
            if (compact.Valid != valid || !actual.SequenceEqual(expected))
                throw new InvalidOperationException($"Compact structural check {checks} failed.");
            ++checks;
        }

        void Move(Plan next)
        {
            snapshot = snapshot.Update(next);
            compact = compact.Update(next);
            plan = next;
            Verify();
        }

        Verify();
        var history = new[] { (plan, snapshot, compact) }.ToList();
        var original = plan;
        var baseTeam = original.Teams[32];
        Plan Replace(Shared<Job> jobs) => original with
        {
            Teams = original.Teams.SetItem(32, baseTeam with { Jobs = jobs })
        };
        Job Late(int j) => baseTeam.Jobs[j] with { End = 20, Workers = 2 };

        var left = baseTeam.Jobs.SetItem(31, Late(31));
        var right = baseTeam.Jobs.SetItem(32, Late(32));
        Move(Replace(left));
        history.Add((plan, snapshot, compact));
        Move(Replace(right)); // Same total and maximum, different late job across a page boundary.
        Move(Replace(right.SetItem(32, right[32] with { Memo = 7 })));
        Move(Replace(right.SetItem(64, Late(64))));
        Move(plan with { Close = 20 }); // Capacity still fails after both late jobs clear.
        Move(plan with { Close = 19 });
        var prior = plan;
        Move(new Plan(prior.Close, Shared<Team>.Create(prior.Teams.Count, t =>
        {
            var row = prior.Teams[t];
            return row with { Jobs = Shared<Job>.Create(row.Jobs.Count, j => row.Jobs[j]) };
        })));
        Move(original);
        Move(Replace(left));
        Move(original); // Cancel a direct edit by restoring the exact previous nodes.

        // Long sums exceed both int boundaries. Empty collections and negative maxima
        // must not introduce a phantom job ending at zero.
        Move(new Plan(int.MinValue, Shared<Team>.Create(3, t => new Team(t, -1,
            Shared<Job>.Create(t == 2 ? 0 : 2, j => new Job(j,
                t == 0 ? int.MaxValue : int.MinValue, int.MinValue, 0))))));
        snapshot = Rules.Capture(plan);
        compact = Rules.CaptureCompact(plan);
        Verify();
        Move(new Plan(int.MinValue, Shared<Team>.Create(1, _ => plan.Teams[1])));
        Move(new Plan(-1, Shared<Team>.Create(1, _ => new Team(1, 0, Shared<Job>.Create(0, j => default)))));
        Move(new Plan(-1, Shared<Team>.Create(0, _ => default)));

        var random = new Random(289);
        for (int step = 0; step < 512; step++)
        {
            if (step % 16 == 0)
            {
                (plan, snapshot, compact) = history[random.Next(history.Count)];
                Verify(); // Revisit the saved snapshot itself before branching from it.
            }
            var next = plan;
            for (int n = random.Next(1, 6); n > 0; n--)
            {
                int t = random.Next(next.Teams.Count);
                var row = next.Teams[t];
                var jobs = row.Jobs;
                if (random.Next(12) == 0 || jobs.Count == 0)
                    jobs = Shared<Job>.Create(random.Next(98), j => new Job(1000 + j, 1, 10, 0));
                else
                {
                    int j = random.Next(jobs.Count);
                    var job = jobs[j];
                    jobs = jobs.SetItem(j, random.Next(3) switch
                    {
                        0 => job with { Workers = random.Next(-5, 9) },
                        1 => job with { End = random.Next(-5, 21) },
                        _ => job with { Memo = random.Next() }
                    });
                }
                if (random.Next(4) == 0) row = row with { Limit = random.Next(-1, 100) };
                next = next with { Teams = next.Teams.SetItem(t, row with { Jobs = jobs }) };
            }
            if (random.Next(3) == 0) next = next with { Close = random.Next(-1, 21) };
            Move(next);
            if (step % 8 == 0) history.Add((plan, snapshot, compact));
        }
        Console.WriteLine($"2 種類の構造差分と全件検査の受否・違反順・対象・値が {checks} 件で一致。");
        CheckPaths();
    }

    private static void CheckPaths()
    {
        static Plan Create() => new(60, Shared<Team>.Create(128, t =>
            new Team(t, 99, Shared<Job>.Create(96, j => new Job(j, 1, t == 0 && j == 64 ? 50 : 10, 0)))));
        var plan = Create();
        var snapshot = Rules.Capture(plan);
        var team = plan.Teams[0];
        var job = team.Jobs[64];
        Snapshot Change(Job next) => snapshot.Update(plan with
        {
            Teams = plan.Teams.SetItem(0, team with { Jobs = team.Jobs.SetItem(64, next) })
        });
        var parent = snapshot.Update(plan with { Close = 40 });
        var issues = new List<Issue>();
        var sink = new Sink(issues);
        var visit = parent.Report(ref sink);
        if (parent.Valid || parent.Stats.Teams != 0 || parent.Stats.Rows != 0 ||
            visit.Teams != 32 || visit.Rows != 32 || !issues.SequenceEqual([new Issue(0, 64, 50, 40)]) ||
            Change(job with { Memo = 5 }).Stats is not { Teams: 1, Rows: 1, ChangedRows: 0 } ||
            Change(job with { Workers = 2 }).Stats is not { Teams: 1, Rows: 1, ChangedRows: 1 } ||
            snapshot.Update(Create()).Stats is not { Teams: 128, Rows: 12288, ChangedRows: 0 })
            throw new InvalidOperationException("Expected structural sharing and page pruning.");
        Console.WriteLine($"128 x 96: parent update reads 0 jobs, one late job visits {visit.Teams} team and {visit.Rows} job summaries. Single edit reads 1 job; copied input reads 12288.");
        CheckMaximum(plan);

        // Compare sorted overlays against building a whole new version. Include
        // cross-page edits, a change to the old maximum and a concurrent limit.
        var rng = new Random(529);
        var expected = new List<Issue>();
        var other = new Sink(expected);
        for (int n = 0; n < 128; ++n)
        {
            var next = plan with { Close = 40 };
            var edits = new List<Snapshot.Edit>();
            foreach (int t in new[] { 127, 64, 32, 31, 0 })
            {
                var group = next.Teams[t] with { Limit = rng.Next(94, 130) };
                var rows = group.Jobs;
                foreach (int j in new[] { 95, 64, 63, 32, 31, 0 })
                {
                    var row = rows[j] with { Workers = rng.Next(1, 6), End = rng.Next(30, 51) };
                    edits.Add(new(t, j, row));
                    rows = rows.SetItem(j, row);
                }
                edits.Add(new(t, group));
                next = next with { Teams = next.Teams.SetItem(t, group with { Jobs = rows }) };
            }
            expected.Clear();
            issues.Clear();
            var version = snapshot.Update(next);
            version.Report(ref other);
            parent.Report(ref sink, edits.ToArray());
            if (!expected.SequenceEqual(issues) || version.Valid != (issues.Count == 0))
                throw new InvalidOperationException("Overlay changed a diagnostic.");
        }
        Console.WriteLine("128 multi-page overlays agreed with the corresponding new versions.");
        issues.Clear();
        try
        {
            snapshot.Report(ref sink, [new(0, 64, job), new(0, 64, job with { Workers = 9 })]);
            throw new InvalidOperationException("Duplicate edit accepted.");
        }
        catch (ArgumentException e) when (e.ParamName == "edits" && issues.Count == 0) { }
    }

    private static void CheckMaximum(Plan plan)
    {
        static Plan End(Plan p, int j, int end)
        {
            var team = p.Teams[0];
            var jobs = team.Jobs.SetItem(j, team.Jobs[j] with { End = end });
            return p with { Teams = p.Teams.SetItem(0, team with { Jobs = jobs }) };
        }

        var first = Rules.CaptureCompact(plan);
        var shortened = plan with { Close = 10 };
        var late = first.Update(shortened);
        var tiedPlan = End(shortened, 0, 50);
        var tied = late.Update(tiedPlan);
        var movedPlan = End(tiedPlan, 64, 10);
        var moved = tied.Update(movedPlan);
        var done = moved.Update(End(movedPlan, 0, 10));
        var issues = new List<Issue>();
        var sink = new Sink(issues);
        var visit = moved.Report(ref sink);
        if (first.Stats.Rows != 12288 || late.Stats.Rows != 0 || late.Valid ||
            tied.Stats.Rows != 1 || moved.Stats.Rows != 1 || done.Stats.Rows != 97 ||
            !done.Valid || visit.Rows != 96 || !issues.SequenceEqual([new Issue(0, 0, 50, 10)]))
            throw new InvalidOperationException("A tied or displaced maximum invalidated the wrong rows.");
        issues.Clear();
        late.Report(ref sink);
        if (!issues.SequenceEqual([new Issue(0, 64, 50, 10)]))
            throw new InvalidOperationException("A branch changed a previous snapshot.");
        Console.WriteLine("Compact: one of two ties removed in 1 comparison; last maximum removed in 1 comparison + 96 row reads. Earlier branch unchanged.");
    }
}
