using System.Collections.Immutable;

namespace Quartz.Impl.Calendar;

/// <summary>An immutable snapshot identified by its excluded dates.</summary>
public sealed class HolidayRevision : IEquatable<HolidayRevision>
{
    internal HolidayRevision(ImmutableSortedSet<DateOnly> days) => Days = new HolidayDayView(days);

    /// <summary>Gets the captured exclusions in ascending order.</summary>
    public IReadOnlySet<DateOnly> Days { get; }

    /// <summary>Returns whether the revisions contain the same excluded dates.</summary>
    public bool Equals(HolidayRevision? other) =>
        other is not null && (ReferenceEquals(Days, other.Days) ||
            (Days.Count == other.Days.Count && Days.SequenceEqual(other.Days)));

    /// <summary>Returns whether the object is a revision with the same excluded dates.</summary>
    public override bool Equals(object? obj) => obj is HolidayRevision other && Equals(other);

    /// <summary>Combines the dates in ascending order so equal revisions hash alike.</summary>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var day in Days)
        {
            hash.Add(day);
        }

        return hash.ToHashCode();
    }
}
