using System.Collections.Immutable;

namespace Demo;

internal sealed class Plan
{
    public int Close { get; }
    public ImmutableArray<Team> Teams { get; }

    private Plan(int close, ImmutableArray<Team> teams) => (Close, Teams) = (close, teams);

    public static Plan Sample()
    {
        static Job Make(int id, string name, int start, int end, int workers) =>
            Job.Create(id, name, WorkWindow.Create(start, end), workers);
        var plan = new Plan(40, [
            new Team(1, "組立班", 6, [
                Make(1, "部品の準備", 0, 10, 2), Make(2, "本体の組立", 10, 25, 3),
                Make(3, "仕上げ", 25, 35, 1)]),
            new Team(2, "検査班", 5, [
                Make(1, "受入検査", 0, 10, 1), Make(2, "動作確認", 15, 30, 2),
                Make(3, "出荷検査", 30, 40, 1)])
        ]);
        return Validated(plan);
    }

    // Two teams share job IDs. Leave room for a valid 1 -> 2 -> 3 worker edit
    // under the same 99-worker limit enforced in the regular sample.
    public static Plan ForComparison(int jobsPerTeam)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(jobsPerTeam, 2);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(jobsPerTeam, 96);
        Team MakeTeam(int id) => new(id, $"班 {id}", 99,
            Enumerable.Range(1, jobsPerTeam).Select(j => Job.Create(j, $"作業 {j}",
                WorkWindow.Create(0, 10), 1)).ToImmutableArray());
        return Validated(new Plan(40, [MakeTeam(1), MakeTeam(2)]));
    }

    // Ties on both sides of position 64, with repeated job IDs in other teams.
    public static Plan ForParentComparison(int teamCount = 8, bool spread = false)
    {
        int End(int id, int j) => spread ? (j <= 3 ? 31 - j : 10)
            : j is 3 or 65 or 96 ? (id == 1 ? 50 : 30) : 10;
        Team MakeTeam(int id) => new(id, $"班 {id}", 99,
            Enumerable.Range(1, 96).Select(j => Job.Create(j, $"作業 {j}",
                WorkWindow.Create(0, End(id, j)), 1)).ToImmutableArray());
        return Validated(new Plan(60, Enumerable.Range(1, teamCount).Select(MakeTeam).ToImmutableArray()));
    }

    private static Plan Validated(Plan plan)
    {
        var errors = new List<Problem>();
        PlanRules.Validate(plan, new GridDraft(), errors, full: true);
        if (errors.Count != 0) throw new InvalidOperationException();
        return plan;
    }

    public List<Problem> Check(GridDraft draft, PlanTotals? totals = null)
    {
        Evaluate(draft, false, out var problems, totals);
        return problems;
    }

    public Plan? TryCommit(GridDraft draft, out List<Problem> problems, PlanTotals? totals = null) =>
        Evaluate(draft, true, out problems, totals);

    private Plan? Evaluate(GridDraft draft, bool commit, out List<Problem> errors, PlanTotals? totals)
    {
        errors = draft.Errors();
        if (totals is null || !totals.TryValidate(this, draft, errors))
            PlanRules.Validate(this, draft, errors, full: commit);
        var close = draft.Close(this);
        int matchedTeams = 0;
        ImmutableArray<Team>.Builder? teams = null;
        for (int i = 0; i < Teams.Length; ++i)
        {
            var team = Teams[i];
            var id = new TeamId(team.Id);
            if (!draft.Touches(id)) continue;
            ++matchedTeams;

            var jobs = team.Jobs;
            if (draft.Jobs(id) is { } batch)
            {
                // Still collect row errors when a different branch has failed.
                // Skip collection copies if we already know commit is impossible.
                if (commit && errors.Count == 0)
                {
                    if (!batch.TryApply(team.Jobs, out jobs, out var problems))
                        Report(id, problems, errors);
                }
                else
                    Report(id, batch.Check(team.Jobs), errors);
            }

            if (commit && errors.Count == 0 && draft.Limit(team) is int limit
                && (limit != team.Limit || jobs != team.Jobs))
            {
                (teams ??= Teams.ToBuilder())[i] = team with { Limit = limit, Jobs = jobs };
            }
        }

        if (matchedTeams != draft.TeamCount)
            errors.Add(new(0, 0, "plan", "変更する班が見つかりません。原本を確認してください。"));
        if (!commit || errors.Count != 0 || close is null) return null;
        if (teams == null && close == Close) return this;
        return new Plan(close.Value, teams?.MoveToImmutable() ?? Teams);
    }

    private static void Report(TeamId team, IReadOnlyList<UpdateProblem<JobId>> problems, List<Problem> errors)
    {
        foreach (var problem in problems)
        {
            if (problem.Kind == UpdateProblemKind.Invalid && problem.Failure is { } failure)
            {
                ReportCells(new RowKey(team, problem.Key), failure, errors);
                continue;
            }

            // Missing or ambiguous identities cannot be assigned to a visible cell.
            var reason = problem.Kind switch
            {
                UpdateProblemKind.MissingKey => "作業が見つかりません。",
                UpdateProblemKind.DuplicateKey => "作業 ID が重複しています。",
                UpdateProblemKind.KeyChanged => "作業 ID は変更できません。",
                _ => throw new InvalidOperationException("Expected a factory diagnostic.")
            };
            errors.Add(new(team.Value, problem.Key.Value, "plan", reason));
        }
    }

    private static void ReportCells(RowKey key, UpdateFailure failure, List<Problem> errors)
    {
        foreach (var v in failure.Violations)
        foreach (string member in v.Members)
        {
            var column = (failure.Path, member) switch
            {
                ("Window", "Start") => Column.Start,
                ("Window", "End") => Column.End,
                ("", "Workers") => Column.Workers,
                _ => throw new InvalidOperationException("Unknown member: " + member)
            };
            var message = v.Code == "Order" ? "終了は開始より後にしてください。" :
                column == Column.Workers ? "人数は 1〜99 人です。" : "0〜60 分で入力してください。";
            errors.Add(Cell.On(key, column).Report(message));
        }
    }
}

// Cross-level rules see the original plus ALL draft changes. No screen row indices.
internal static class PlanRules
{
    public static void Validate(Plan plan, GridDraft draft, List<Problem> errors, bool full)
    {
        var close = draft.Close(plan);
        if (close is < 1 or > 60)
            errors.Add(Cell.Close.Report("終業は 1〜60 分で入力してください。"));
        foreach (var team in plan.Teams)
        {
            // A local edit affects this team. A close change affects every team.
            // New rules with other dependencies need their own safe scope.
            bool local = full || draft.Touches(new(team.Id));
            if (!local && !draft.ChangesClose) continue;
            int? limit = draft.Limit(team);
            if (limit is < 1 or > 99)
                errors.Add(Cell.Limit(team.Id).Report("上限は 1〜99 人です。"));
            long? total = 0;
            foreach (var job in team.Jobs)
            {
                var key = RowKey.Of(team, job);
                int? end = draft.End(key, job);
                if (end > close && close is >= 1 and <= 60 && end <= 60)
                    ReportEnd(team, job, end.Value, close.Value, errors);
                if (!local) continue;
                int? count = draft.Workers(key, job);
                total += count is >= 1 and <= 99 ? count : null;
            }
            if (total > limit && limit is >= 1 and <= 99)
                ReportLimit(team, total.Value, limit.Value, errors);
        }
    }

    internal static void ReportEnd(Team team, Job job, int end, int close, List<Problem> errors)
    {
        errors.Add(Cell.On(RowKey.Of(team, job), Column.End).Report($"終業の {close} 分を超えています。"));
        errors.Add(Cell.Close.Report($"{team.Name}の「{job.Name}」は {end} 分に終了します。"));
    }

    internal static void ReportLimit(Team team, long total, int limit, List<Problem> errors)
    {
        string message = $"{team.Name}は合計 {total} 人で、上限 {limit} 人を超えています。";
        errors.Add(Cell.Limit(team.Id).Report(message));
        foreach (var job in team.Jobs)
            errors.Add(Cell.On(RowKey.Of(team, job), Column.Workers).Report(message));
    }
}
