using System.Collections;
using Immutive.ValueCollections;

namespace Quartz.Impl.Calendar;

public sealed partial class HolidayCalendar
{
    private readonly ExcludedDaysView excludedDays = new();

    /// <summary>Gets a live view of this calendar's excluded dates in ascending order.</summary>
    public IReadOnlySet<DateOnly> DaysExcluded => excludedDays;

    /// <summary>Excludes the date and returns true if it was newly added.</summary>
    public bool AddExcludedDay(DateOnly day) => UpdateDates(excludedDays.Current.Add(day));

    /// <summary>Removes the exclusion and returns true if the date was present.</summary>
    public bool RemoveExcludedDay(DateOnly day) => UpdateDates(excludedDays.Current.Remove(day));

    /// <summary>Checks whether this calendar itself excludes the date.</summary>
    public bool IsDayExcluded(DateOnly day) => excludedDays.Contains(day);

    /// <summary>Captures the current set of excluded dates.</summary>
    public HolidayRevision CaptureRevision() => new(excludedDays.Current);

    /// <summary>Attempts the moves only if the current exclusions match the expected revision.</summary>
    public bool TryReschedule(HolidayRevision expected, IEnumerable<(DateOnly From, DateOnly To)> moves)
    {
        ArgumentNullException.ThrowIfNull(expected);
        ArgumentNullException.ThrowIfNull(moves);

        return expected.Snapshot.Equals(excludedDays.Current) && TryReschedule(moves);
    }

    /// <summary>Moves exclusions simultaneously, returning false without changes if any move is invalid.</summary>
    public bool TryReschedule(IEnumerable<(DateOnly From, DateOnly To)> moves)
    {
        ArgumentNullException.ThrowIfNull(moves);

        var remaining = excludedDays.Current;
        var destinations = new HashSet<DateOnly>();
        bool valid = true;

        // Removing each source locally also catches repeated sources.
        foreach (var (from, to) in moves)
        {
            if (!remaining.Contains(from) || !destinations.Add(to))
            {
                valid = false;
                continue;
            }

            remaining = remaining.Remove(from);
        }

        // A destination may be vacated by a later move in the same batch.
        if (!valid || remaining.Overlaps(destinations))
        {
            return false;
        }

        excludedDays.Current = remaining.Union(destinations);
        return true;
    }

    private bool UpdateDates(ValueSortedSet<DateOnly> next)
    {
        int previousCount = excludedDays.Count;
        excludedDays.Current = next;
        return next.Count != previousCount;
    }

    private void CopyDatesTo(HolidayCalendar clone) => clone.excludedDays.Current = excludedDays.Current;

    // Each calendar owns its view, but clones can share the immutable snapshot.
    private sealed class ExcludedDaysView : IReadOnlySet<DateOnly>
    {
        public ValueSortedSet<DateOnly> Current { get; set; } = ValueSortedSet<DateOnly>.Empty;

        public int Count => Current.Count;
        public bool Contains(DateOnly item) => Current.Contains(item);
        public bool IsProperSubsetOf(IEnumerable<DateOnly> other) => Current.IsProperSubsetOf(other);
        public bool IsProperSupersetOf(IEnumerable<DateOnly> other) => Current.IsProperSupersetOf(other);
        public bool IsSubsetOf(IEnumerable<DateOnly> other) => Current.IsSubsetOf(other);
        public bool IsSupersetOf(IEnumerable<DateOnly> other) => Current.IsSupersetOf(other);
        public bool Overlaps(IEnumerable<DateOnly> other) => Current.Overlaps(other);
        public bool SetEquals(IEnumerable<DateOnly> other) => Current.SetEquals(other);
        public IEnumerator<DateOnly> GetEnumerator() => Current.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
