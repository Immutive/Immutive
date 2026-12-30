using System.Collections.Immutable;

namespace Quartz.Impl.Calendar;

/// <summary>An immutable snapshot identified by its set of excluded dates.</summary>
public sealed class HolidayRevision : IEquatable<HolidayRevision>
{
    internal HolidayRevision(IEnumerable<DateOnly> days)
    {
        Days = days.ToImmutableSortedSet();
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
}
