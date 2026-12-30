using System.Collections.Immutable;

namespace Quartz.Impl.Calendar;

/// <summary>An immutable snapshot of a calendar's excluded dates.</summary>
public sealed class HolidayRevision : IEquatable<HolidayRevision>
{
    internal HolidayRevision(ImmutableSortedSet<DateOnly> days)
    {
        Snapshot = days;
        Days = new HolidayDayView(days);
    }

    internal ImmutableSortedSet<DateOnly> Snapshot { get; }

    /// <summary>Gets the captured dates in ascending order.</summary>
    public IReadOnlySet<DateOnly> Days { get; }

    /// <summary>Checks whether both revisions contain the same dates.</summary>
    public bool Equals(HolidayRevision? other) => other is not null && Matches(other.Snapshot);

    internal bool Matches(ImmutableSortedSet<DateOnly> other) =>
        ReferenceEquals(Snapshot, other) ||
        (Snapshot.Count == other.Count && Snapshot.SequenceEqual(other));

    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is HolidayRevision other && Equals(other);

    /// <summary>Returns a hash code for the captured set of dates.</summary>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var day in Snapshot) hash.Add(day);
        return hash.ToHashCode();
    }
}
