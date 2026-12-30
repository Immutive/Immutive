using System.Collections;

namespace Quartz.Impl.Calendar;

/// <summary>An immutable snapshot identified by its set of excluded dates.</summary>
public sealed class HolidayRevision : IEquatable<HolidayRevision>
{
    internal HolidayRevision(IEnumerable<DateOnly> days)
    {
        Days = new Snapshot(days);
    }

    /// <summary>Gets the excluded dates in ascending order.</summary>
    public IReadOnlySet<DateOnly> Days { get; }

    /// <summary>Returns whether both revisions contain the same dates.</summary>
    public bool Equals(HolidayRevision? other) =>
        other is not null && Days.SetEquals(other.Days);

    /// <summary>Returns whether the object is a revision with the same dates.</summary>
    public override bool Equals(object? obj) => Equals(obj as HolidayRevision);

    /// <summary>Computes a hash from the dates in ascending order.</summary>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var day in Days)
        {
            hash.Add(day);
        }

        return hash.ToHashCode();
    }

    // Keep the sorted copy private, even from callers casting the view to other interfaces.
    // SortedSet handles repeated dates in the other sequence for all set comparisons.
    private sealed class Snapshot(IEnumerable<DateOnly> days) : IReadOnlySet<DateOnly>
    {
        private readonly SortedSet<DateOnly> dates = new(days);

        int IReadOnlyCollection<DateOnly>.Count => dates.Count;
        bool IReadOnlySet<DateOnly>.Contains(DateOnly item) => dates.Contains(item);
        bool IReadOnlySet<DateOnly>.IsSubsetOf(IEnumerable<DateOnly> other) => dates.IsSubsetOf(other);
        bool IReadOnlySet<DateOnly>.IsSupersetOf(IEnumerable<DateOnly> other) => dates.IsSupersetOf(other);
        bool IReadOnlySet<DateOnly>.IsProperSubsetOf(IEnumerable<DateOnly> other) => dates.IsProperSubsetOf(other);
        bool IReadOnlySet<DateOnly>.IsProperSupersetOf(IEnumerable<DateOnly> other) => dates.IsProperSupersetOf(other);
        bool IReadOnlySet<DateOnly>.Overlaps(IEnumerable<DateOnly> other) => dates.Overlaps(other);
        bool IReadOnlySet<DateOnly>.SetEquals(IEnumerable<DateOnly> other) => dates.SetEquals(other);
        IEnumerator<DateOnly> IEnumerable<DateOnly>.GetEnumerator() => dates.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => dates.GetEnumerator();
    }
}
