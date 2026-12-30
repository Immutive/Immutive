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
