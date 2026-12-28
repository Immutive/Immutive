global using Immutive.Updates;
using System.Collections.Immutable;
using System.ComponentModel.DataAnnotations;
using Immutive.Invariants;

namespace Demo;

[GenerateInvariantFactory]
public sealed partial class WorkWindow
{
    [Range(0, 60)] public int Start { get; }
    [Range(0, 60)] public int End { get; }

    [Invariant(nameof(Start), nameof(End), Code = "Order")]
    private static bool Ordered(int start, int end) => start < end;
}

[GenerateInvariantFactory]
public sealed partial class Job
{
    [Range(1, int.MaxValue)] public int Id { get; }
    public string Name { get; }
    public WorkWindow Window { get; }
    [Range(1, 99)] public int Workers { get; }
}

// The aggregate's public boundary is Plan. Its constructor is private.
internal sealed record Team(int Id, string Name, int Limit, ImmutableArray<Job> Jobs);
internal readonly record struct TeamId(int Value);
internal readonly record struct JobId(int Value);
internal readonly record struct RowKey(TeamId Team, JobId Job)
{
    public static RowKey Of(Team team, Job job) => new(new(team.Id), new(job.Id));
}

internal partial struct JobChanges
{
    // One declaration per row shape. Each field can be edited independently.
    [GenerateUpdates]
    public static (int Start, int End, int Workers) Values(Job p)
        => (p.Window.Start, p.Window.End, p.Workers);
}
