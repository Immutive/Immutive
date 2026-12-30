using System.Collections;

namespace Quartz.Impl.Calendar;

/// <summary>
/// An immutable snapshot identified by its excluded days.
/// </summary>
public sealed class HolidayRevision : IEquatable<HolidayRevision>
{
    internal HolidayRevision(IEnumerable<DateOnly> days)
    {
        Days = new SnapshotDays(days);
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

    // Keep the sorted copy private so casts cannot expose a mutable collection.
    private sealed class SnapshotDays(IEnumerable<DateOnly> days) : IReadOnlySet<DateOnly>
    {
        private readonly SortedSet<DateOnly> set = new(days);

        public int Count => set.Count;
        public bool Contains(DateOnly item) => set.Contains(item);
        public bool IsProperSubsetOf(IEnumerable<DateOnly> other) => set.IsProperSubsetOf(other);
        public bool IsProperSupersetOf(IEnumerable<DateOnly> other) => set.IsProperSupersetOf(other);
        public bool IsSubsetOf(IEnumerable<DateOnly> other) => set.IsSubsetOf(other);
        public bool IsSupersetOf(IEnumerable<DateOnly> other) => set.IsSupersetOf(other);
        public bool Overlaps(IEnumerable<DateOnly> other) => set.Overlaps(other);
        public bool SetEquals(IEnumerable<DateOnly> other) => set.SetEquals(other);
        public IEnumerator<DateOnly> GetEnumerator() => set.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
