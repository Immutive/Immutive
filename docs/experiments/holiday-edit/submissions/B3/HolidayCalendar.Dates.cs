using System.Collections;
using System.Collections.Immutable;

namespace Quartz.Impl.Calendar;

public sealed partial class HolidayCalendar
{
    private readonly LiveDayView excludedDays = new();

    /// <summary>Gets a live view of this calendar's excluded dates in ascending order.</summary>
    public IReadOnlySet<DateOnly> DaysExcluded => excludedDays;

    /// <summary>Excludes the date and returns true if it was newly excluded.</summary>
    public bool AddExcludedDay(DateOnly day) => excludedDays.Replace(excludedDays.Dates.Add(day));

    /// <summary>Removes the exclusion and returns true if the date was excluded.</summary>
    public bool RemoveExcludedDay(DateOnly day) => excludedDays.Replace(excludedDays.Dates.Remove(day));

    /// <summary>Returns whether this calendar itself excludes the date.</summary>
    public bool IsDayExcluded(DateOnly day) => excludedDays.Contains(day);

    /// <summary>Captures this calendar's current exclusions as an immutable revision.</summary>
    public HolidayRevision CaptureRevision() => new(excludedDays.Dates);

    /// <summary>Attempts the moves only if the current exclusions match the expected revision.</summary>
    public bool TryReschedule(HolidayRevision expected, IEnumerable<(DateOnly From, DateOnly To)> moves) =>
        TryRescheduleIfCurrent(expected, moves, null);

    /// <summary>Attempts the moves if the revision matches and all sources and destinations are after the lock date.</summary>
    public bool TryReschedule(HolidayRevision expected, IEnumerable<(DateOnly From, DateOnly To)> moves, DateOnly lockedThrough) =>
        TryRescheduleIfCurrent(expected, moves, lockedThrough);

    private bool TryRescheduleIfCurrent(HolidayRevision expected, IEnumerable<(DateOnly From, DateOnly To)> moves, DateOnly? lockedThrough)
    {
        ArgumentNullException.ThrowIfNull(expected);
        ArgumentNullException.ThrowIfNull(moves);
        return expected.Equals(CaptureRevision()) && TryRescheduleCore(moves, lockedThrough);
    }

    /// <summary>Moves exclusions simultaneously, returning false without changes if any move is invalid.</summary>
    public bool TryReschedule(IEnumerable<(DateOnly From, DateOnly To)> moves)
    {
        ArgumentNullException.ThrowIfNull(moves);
        return TryRescheduleCore(moves, null);
    }

    private bool TryRescheduleCore(IEnumerable<(DateOnly From, DateOnly To)> moves, DateOnly? lockedThrough)
    {
        var remaining = excludedDays.Dates.ToBuilder();
        var seen = new HashSet<(DateOnly From, DateOnly To)>();
        var destinations = new HashSet<DateOnly>();
        bool valid = true;
        foreach (var (from, to) in moves)
        {
            // Keep reading after a violation, and process identical moves only once.
            if (!valid || !seen.Add((from, to)))
            {
                continue;
            }

            if ((lockedThrough is DateOnly cutoff && (from <= cutoff || to <= cutoff)) ||
                !remaining.Remove(from) || !destinations.Add(to))
            {
                valid = false;
            }
        }

        // Only dates that were not moved can block a destination.
        if (!valid || remaining.Overlaps(destinations))
        {
            return false;
        }

        remaining.UnionWith(destinations);
        excludedDays.Replace(remaining.ToImmutable());
        return true;
    }

    private void CopyDatesTo(HolidayCalendar clone) => clone.excludedDays.Replace(excludedDays.Dates);

    // Each calendar owns its view. Clones can share the immutable dates until a change.
    private sealed class LiveDayView() : HolidayDayView(ImmutableSortedSet<DateOnly>.Empty)
    {
        public bool Replace(ImmutableSortedSet<DateOnly> dates)
        {
            if (ReferenceEquals(Dates, dates))
            {
                return false;
            }

            Dates = dates;
            return true;
        }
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
