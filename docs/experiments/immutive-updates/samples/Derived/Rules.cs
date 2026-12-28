namespace Demo.Structural;

// Immutable input to the cross-level checks. An input can be an uncommitted draft.
internal readonly record struct Job(int Id, int Workers, int End, int Memo);
internal readonly record struct Team(int Id, int Limit, Shared<Job> Jobs);
internal readonly record struct Plan(int Close, Shared<Team> Teams);

[Derive]
internal static partial class Rules
{
    public static bool Capacity(Plan p) =>
        p.Teams.All(t => t.Jobs.Sum(j => (long)j.Workers) <= t.Limit);

    public static bool Closing(Plan p) =>
        p.Teams.All(t => t.Jobs.All(j => j.End <= p.Close));
}
