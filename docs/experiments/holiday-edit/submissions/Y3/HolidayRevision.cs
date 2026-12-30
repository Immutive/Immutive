using System.Collections.Immutable;

namespace Quartz.Impl.Calendar;

/// <summary>An immutable snapshot of a calendar's excluded dates.</summary>
public sealed class HolidayRevision : IEquatable<HolidayRevision>
{
    internal HolidayRevision(ImmutableSortedSet<DateOnly> days) => Snapshot = days;

    internal ImmutableSortedSet<DateOnly> Snapshot { get; }

    /// <summary>Gets the captured dates in ascending order.</summary>
    public IReadOnlySet<DateOnly> Days => Snapshot;

    /// <summary>Checks whether both revisions contain the same dates.</summary>
    public bool Equals(HolidayRevision? other) => other is not null && Snapshot.Equals(other.Snapshot);

    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is HolidayRevision other && Equals(other);

    /// <summary>Returns a hash code for the captured set of dates.</summary>
    public override int GetHashCode() => Snapshot.GetHashCode();
}
