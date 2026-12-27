using TypedUpdates;

namespace Standalone;

// Plain record, including names that would conflict with methods on the model.
internal sealed record Job(int With, int TryWith, Version? Runtime);

internal static partial class JobUpdate
{
    [Generate]
    private static Job? Build(Job original, int With, int TryWith, Version? Runtime, out string? error)
    {
        error = With > TryWith ? "Order" : Runtime?.Major > TryWith ? "Maximum" : null;
        return error is null ? new Job(With, TryWith, Runtime) : null;
    }

    internal static Job? Upgrade(Job original, int major, int maximum, out string? error)
    {
        if (original.Runtime is null)
        {
            error = "Runtime.Missing";
            return null;
        }
        var runtime = VersionUpdate.From(original.Runtime).SetMajor(major).Commit(out error);
        if (runtime is null)
            return null;
        return From(original).SetRuntime(runtime).SetTryWith(maximum).Commit(out error);
    }
}

// Framework class. Preserve the distinction between unspecified and zero components.
internal static partial class VersionUpdate
{
    [Generate]
    private static Version? Build(Version original, int Major, int Minor, out string? error)
    {
        error = Major < 0 || Minor < 0 ? "Runtime.Range" : null;
        if (error is not null)
            return null;
        return original.Build < 0 ? new(Major, Minor)
            : original.Revision < 0 ? new(Major, Minor, original.Build)
            : new(Major, Minor, original.Build, original.Revision);
    }
}

// Only the owner can carry the hidden state across a validated change.
internal sealed class Lease
{
    private readonly object owner;
    internal int Seats { get; }
    private Lease(object owner, int seats) => (this.owner, Seats) = (owner, seats);
    internal static Lease Open() => new(new object(), 1);
    internal bool SameOwner(Lease other) => ReferenceEquals(owner, other.owner);
    internal Lease? Resize(int seats, int limit) => seats > 0 && seats <= limit ? new(owner, seats) : null;
}

internal static partial class LeaseUpdate
{
    [Generate]
    private static Lease? Build(Lease original, int Seats, [Input] int Limit, out string? error)
    {
        var updated = original.Resize(Seats, Limit);
        error = updated is null ? "Seats" : null;
        return updated;
    }
}

internal static class Program
{
    private static void Check(bool ok, string test)
    {
        if (!ok)
            throw new InvalidOperationException(test);
    }

    public static void Main()
    {
        var job = new Job(2, 5, new Version(4, 1, 0, 7));
        var first = JobUpdate.From(job).SetWith(8);
        Check(first.Commit(out var reason) is null && reason == "Order", "single write");
        var next = first.SetTryWith(10).SetTryWith(9).Commit(out reason);
        Check(next is { With: 8, TryWith: 9 } && reason is null &&
              ReferenceEquals(next.Runtime, job.Runtime), "combined writes, sharing");
        Check(first.Commit(out reason) is null && reason == "Order", "no mutation through copies");
        Check(JobUpdate.From(job).SetWith(default).Commit(out _)?.With == 0, "explicit default");
        Check(JobUpdate.From(job).SetRuntime(null).Commit(out reason) is { Runtime: null } &&
              reason is null, "delete");
        var missing = job with { Runtime = null };
        Check(JobUpdate.Upgrade(missing, 8, 9, out reason) is null && reason == "Runtime.Missing", "missing");
        Check(JobUpdate.Upgrade(job, -1, 9, out reason) is null && reason == "Runtime.Range", "child");
        Check(JobUpdate.Upgrade(job, 8, 7, out reason) is null && reason == "Maximum", "parent");
        Check(JobUpdate.Upgrade(job, 8, 9, out reason) is { TryWith: 9, Runtime: var runtime } &&
              runtime == new Version(8, 1, 0, 7) && reason is null, "nested");
        Check(job == new Job(2, 5, new Version(4, 1, 0, 7)), "original");
        Check(JobUpdate.From(job with { With = 6 }).Commit(out reason) is null && reason == "Order",
            "no bypass on empty edits to an unchecked record");
        foreach (var version in new[] { new Version(1, 2), new Version(1, 2, 0), new Version(1, 2, 0, 0) })
            Check(VersionUpdate.From(version).Commit(out _) == version, "version precision");
        var lease = Lease.Open();
        Check(LeaseUpdate.From(lease, 3).SetSeats(4).Commit(out reason) is null && reason == "Seats", "limit");
        var resized = LeaseUpdate.From(lease, 4).SetSeats(4).Commit(out reason);
        Check(resized is { Seats: 4 } && reason is null && lease.Seats == 1 &&
              lease.SameOwner(resized) && !lease.SameOwner(Lease.Open()), "hidden owner");

        try
        {
            default(JobUpdate.Change).SetWith(2).Commit(out _);
            throw new Exception("default change accepted");
        }
        catch (InvalidOperationException) { }
        try
        {
            JobUpdate.From(null!);
            throw new Exception("null source accepted");
        }
        catch (ArgumentNullException) { }
        Console.WriteLine("B standalone passed");
    }
}

#if B_NEGATIVE
internal static partial class BadUpdate
{
    [Generate]
    private static Job? Build(Job original, int Typo, out string? error) => throw new NotSupportedException();
}
internal static class BadCalls
{
    private static object Escape(Job job) => JobUpdate.From(job);
    private static void WrongType(Job job) => JobUpdate.From(job).SetRuntime("8");
    private static void MissingInput(Lease lease) => LeaseUpdate.From(lease);
}
#endif
