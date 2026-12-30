namespace Quartz.Impl.Calendar;

public sealed partial class HolidayCalendar
{
    private readonly SortedSet<DateOnly> excludedDays = [];

    /// <summary>Gets a live view of the excluded dates in ascending order.</summary>
    public IReadOnlySet<DateOnly> DaysExcluded => excludedDays;

    /// <summary>Excludes the date and returns true if it was newly excluded.</summary>
    public bool AddExcludedDay(DateOnly day) => excludedDays.Add(day);

    /// <summary>Removes the date and returns true if it was previously excluded.</summary>
    public bool RemoveExcludedDay(DateOnly day) => excludedDays.Remove(day);

    /// <summary>Returns whether this calendar itself excludes the date.</summary>
    public bool IsDayExcluded(DateOnly day) => excludedDays.Contains(day);

    /// <summary>Captures an immutable snapshot of this calendar's excluded dates.</summary>
    public HolidayRevision CaptureRevision() => new(excludedDays);

    /// <summary>Attempts the moves only if the excluded dates still match the expected revision.</summary>
    public bool TryReschedule(HolidayRevision expected, IEnumerable<(DateOnly From, DateOnly To)> moves) =>
        TryRescheduleIfCurrent(expected, moves, null);

    /// <summary>Requires a matching revision and both dates of every move to be after the cutoff.</summary>
    public bool TryReschedule(HolidayRevision expected, IEnumerable<(DateOnly From, DateOnly To)> moves, DateOnly lockedThrough) =>
        TryRescheduleIfCurrent(expected, moves, lockedThrough);

    private bool TryRescheduleIfCurrent(HolidayRevision expected, IEnumerable<(DateOnly From, DateOnly To)> moves, DateOnly? lockedThrough)
    {
        ArgumentNullException.ThrowIfNull(expected);
        ArgumentNullException.ThrowIfNull(moves);

        return excludedDays.SetEquals(expected.Days) && TryRescheduleCore(moves, lockedThrough);
    }

    /// <summary>Applies distinct moves simultaneously, returning false without changes if any move is invalid.</summary>
    public bool TryReschedule(IEnumerable<(DateOnly From, DateOnly To)> moves)
    {
        ArgumentNullException.ThrowIfNull(moves);
        return TryRescheduleCore(moves, null);
    }

    private bool TryRescheduleCore(IEnumerable<(DateOnly From, DateOnly To)> moves, DateOnly? lockedThrough)
    {
        Dictionary<DateOnly, DateOnly> movesBySource = [];
        HashSet<DateOnly> destinations = [];
        bool valid = true;

        // Finish enumeration and disposal before returning or changing the calendar.
        foreach (var (from, to) in moves)
        {
            if (!valid)
            {
                continue;
            }

            if (movesBySource.TryGetValue(from, out var previous))
            {
                valid = previous == to;
                continue;
            }

            if (from <= lockedThrough || to <= lockedThrough || !excludedDays.Contains(from) || !destinations.Add(to))
            {
                valid = false;
                continue;
            }

            movesBySource.Add(from, to);
        }

        if (!valid)
        {
            return false;
        }

        foreach (var day in destinations)
        {
            if (excludedDays.Contains(day) && !movesBySource.ContainsKey(day))
            {
                return false;
            }
        }

        excludedDays.ExceptWith(movesBySource.Keys);
        excludedDays.UnionWith(destinations);
        return true;
    }

    private void CopyDatesTo(HolidayCalendar clone) => clone.excludedDays.UnionWith(excludedDays);
}
