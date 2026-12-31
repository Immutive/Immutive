using System.Collections.Immutable;
using Immutive.StateMachines;

namespace Workflows;

// A flat cell identifies a job by both keys. Each team can have its own job 1.
internal static class Grid
{
    // The journal compares values after serialization, including collection contents.
    internal sealed record Rows<T>(ImmutableList<T> Values)
    {
        public bool Equals(Rows<T>? other) => other != null && Values.SequenceEqual(other.Values);
        public override int GetHashCode()
        {
            var hash = new HashCode();
            foreach (var item in Values) hash.Add(item);
            return hash.ToHashCode();
        }
    }

    internal sealed record Job(int Id, int Units);
    internal sealed record Team(int Id, int Limit, Rows<Job> Jobs);
    internal sealed record Plan(int Limit, Rows<Team> Teams);
    internal sealed record Edit(int Team, int Job, int Units);

    internal static readonly Transition<Plan, Edit, Plan> Transition = new(
        new Plan(14, new([
            new Team(10, 10, new([new Job(1, 2), new Job(2, 3)])),
            new Team(20, 10, new([new Job(1, 3), new Job(2, 2)]))
        ])), Change, Fits);

    private static bool Fits(Plan plan)
    {
        long total = 0;
        foreach (var team in plan.Teams.Values)
        {
            long used = 0;
            foreach (var job in team.Jobs.Values)
            {
                if (job.Units < 0) return false;
                used += job.Units;
            }
            if (used > team.Limit) return false;
            total += used;
        }
        return total <= plan.Limit;
    }

    private static Decision<Plan, Plan> Change(Plan plan, Edit edit)
    {
        var teams = plan.Teams.Values;
        int t = teams.FindIndex(team => team.Id == edit.Team);
        if (t < 0) return Decision<Plan, Plan>.Reject("Unknown team.");
        var jobs = teams[t].Jobs.Values;
        int j = jobs.FindIndex(job => job.Id == edit.Job);
        if (j < 0 || edit.Units < 0) return Decision<Plan, Plan>.Reject("Unknown job or negative units.");

        // Copy the edited path only. The invariant checks both levels before any export.
        var job = jobs[j] with { Units = edit.Units };
        var team = teams[t] with { Jobs = new(jobs.SetItem(j, job)) };
        var next = plan with { Teams = new(teams.SetItem(t, team)) };
        return Decision<Plan, Plan>.Accept(next, next);
    }

    internal static string Render(Plan plan) =>
        "team,job,units\n" + string.Concat(
            from team in plan.Teams.Values
            from job in team.Jobs.Values
            select FormattableString.Invariant($"{team.Id},{job.Id},{job.Units}\n"));
}
