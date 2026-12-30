namespace Quartz.Impl.Calendar;

public sealed partial class HolidayCalendar
{
    /// <summary>
    /// Moves excluded days simultaneously, allowing swaps and cycles.
    /// </summary>
    /// <returns>True on success, or false if any move is invalid. Invalid moves leave the calendar unchanged.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="moves"/> is null.</exception>
    public bool TryReschedule(IEnumerable<(DateOnly From, DateOnly To)> moves)
    {
        ArgumentNullException.ThrowIfNull(moves);

        var sources = new HashSet<DateOnly>();
        var destinations = new HashSet<DateOnly>();
        bool valid = true;

        // Finish enumerating and disposing the input even after an invalid move.
        foreach (var (from, to) in moves)
        {
            if (!dates.Contains(from) || !sources.Add(from) || !destinations.Add(to))
            {
                valid = false;
            }
        }

        if (!valid)
        {
            return false;
        }

        // An occupied destination must be vacated by the same batch.
        foreach (var day in destinations)
        {
            if (dates.Contains(day) && !sources.Contains(day))
            {
                return false;
            }
        }

        dates.ExceptWith(sources);
        dates.UnionWith(destinations);
        return true;
    }
}
