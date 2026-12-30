using System.Collections;
using System.Collections.Immutable;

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

    /// <summary>Applies each distinct move once if the current exclusions match the expected revision.</summary>
    public bool TryReschedule(HolidayRevision expected, IEnumerable<(DateOnly From, DateOnly To)> moves)
    {
        ArgumentNullException.ThrowIfNull(expected);
        return TryRescheduleCore(expected, moves, null);
    }

    /// <summary>Requires a matching revision and both dates of every distinct move to be after the cutoff.</summary>
    public bool TryReschedule(HolidayRevision expected, IEnumerable<(DateOnly From, DateOnly To)> moves,
        DateOnly lockedThrough)
    {
        ArgumentNullException.ThrowIfNull(expected);
        return TryRescheduleCore(expected, moves, lockedThrough);
    }

    /// <summary>Applies distinct moves simultaneously, returning false without changes if any move is invalid.</summary>
    public bool TryReschedule(IEnumerable<(DateOnly From, DateOnly To)> moves) =>
        TryRescheduleCore(null, moves, null);

    private bool TryRescheduleCore(HolidayRevision? expected, IEnumerable<(DateOnly From, DateOnly To)> moves,
        DateOnly? lockedThrough)
    {
        ArgumentNullException.ThrowIfNull(moves);

        var remaining = excludedDays.Current;
        if (expected is not null && !expected.Matches(remaining))
        {
            return false;
        }

        var sourceByDestination = new Dictionary<DateOnly, DateOnly>();
        bool valid = true;

        foreach (var (from, to) in moves)
        {
            // Only an identical move may reuse a destination.
            if (sourceByDestination.TryGetValue(to, out var previousSource))
            {
                valid &= previousSource == from;
                continue;
            }

            if (!remaining.Contains(from) || (lockedThrough is DateOnly cutoff && (from <= cutoff || to <= cutoff)))
            {
                valid = false;
                continue;
            }

            sourceByDestination.Add(to, from);
            remaining = remaining.Remove(from);
        }

        // A destination may be vacated by a later move in the same batch.
        var destinations = sourceByDestination.Keys;
        if (!valid || remaining.Overlaps(destinations))
        {
            return false;
        }

        excludedDays.Current = remaining.Union(destinations);
        return true;
    }

    private bool UpdateDates(ImmutableSortedSet<DateOnly> next)
    {
        int previousCount = excludedDays.Count;
        excludedDays.Current = next;
        return next.Count != previousCount;
    }

    private void CopyDatesTo(HolidayCalendar clone) => clone.excludedDays.Current = excludedDays.Current;

    // Each calendar owns its view, but clones can share the immutable snapshot.
    private sealed class ExcludedDaysView() : HolidayDayView(ImmutableSortedSet<DateOnly>.Empty)
    {
        public ImmutableSortedSet<DateOnly> Current { get => Dates; set => Dates = value; }
    }
}

// Both snapshots and live views use the same set semantics.
internal class HolidayDayView(ImmutableSortedSet<DateOnly> dates) : IReadOnlySet<DateOnly>
{
    public ImmutableSortedSet<DateOnly> Dates { get; private protected set; } = dates;

    public int Count => Dates.Count;
    public bool Contains(DateOnly item) => Dates.Contains(item);
    public bool IsSubsetOf(IEnumerable<DateOnly> other) => Dates.IsSubsetOf(other);
    public bool IsProperSubsetOf(IEnumerable<DateOnly> other) => Dates.IsProperSubsetOf(other);
    public bool IsSupersetOf(IEnumerable<DateOnly> other) => Dates.IsSupersetOf(other);

    // Repeated dates must count only once when comparing cardinalities.
    public bool IsProperSupersetOf(IEnumerable<DateOnly> other) => Dates.IsProperSupersetOf(other.Distinct());

    public bool Overlaps(IEnumerable<DateOnly> other) => Dates.Overlaps(other);
    public bool SetEquals(IEnumerable<DateOnly> other) => Dates.SetEquals(other);
    public IEnumerator<DateOnly> GetEnumerator() => Dates.GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
