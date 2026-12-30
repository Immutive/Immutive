using System.Collections.Immutable;

namespace Quartz.Impl.Calendar;

/// <summary>
/// An immutable snapshot identified by its excluded days.
/// </summary>
public sealed class HolidayRevision : IEquatable<HolidayRevision>
{
    internal HolidayRevision(IEnumerable<DateOnly> days)
    {
        Days = days.ToImmutableSortedSet();
    }

    /// <summary>
    /// Gets the captured excluded days in ascending order.
    /// </summary>
    public IReadOnlySet<DateOnly> Days { get; }

    /// <summary>
    /// Returns whether the other revision contains the same excluded days.
    /// </summary>
    public bool Equals(HolidayRevision? other) =>
        other is not null && Days.SetEquals(other.Days);

    /// <summary>
    /// Returns whether the object is a revision with the same excluded days.
    /// </summary>
    public override bool Equals(object? obj) => Equals(obj as HolidayRevision);

    /// <summary>
    /// Computes a hash from the excluded days in ascending order.
    /// </summary>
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
