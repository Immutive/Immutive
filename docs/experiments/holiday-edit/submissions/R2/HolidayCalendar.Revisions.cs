namespace Quartz.Impl.Calendar;

public sealed partial class HolidayCalendar
{
    /// <summary>
    /// Captures an immutable snapshot of the current excluded days.
    /// </summary>
    public HolidayRevision CaptureRevision() => new HolidayRevision(dates);

    /// <summary>
    /// Applies the moves only if the current excluded days match the expected revision.
    /// </summary>
    /// <returns>True if the revision matches and all moves are valid.</returns>
    /// <exception cref="ArgumentNullException">Either argument is null.</exception>
    public bool TryReschedule(HolidayRevision expected, IEnumerable<(DateOnly From, DateOnly To)> moves)
    {
        ArgumentNullException.ThrowIfNull(expected);
        ArgumentNullException.ThrowIfNull(moves);

        return dates.SetEquals(expected.Days) && TryReschedule(moves);
    }
}
