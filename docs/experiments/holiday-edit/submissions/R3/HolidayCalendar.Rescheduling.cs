namespace Quartz.Impl.Calendar;

public sealed partial class HolidayCalendar
{
    /// <summary>
    /// Moves excluded days simultaneously, allowing swaps and cycles. Identical moves count once.
    /// </summary>
    /// <returns>True on success, or false if any move is invalid. Invalid moves leave the calendar unchanged.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="moves"/> is null.</exception>
    public bool TryReschedule(IEnumerable<(DateOnly From, DateOnly To)> moves) =>
        TryRescheduleCore(moves, lockedThrough: null);

    private bool TryRescheduleCore(IEnumerable<(DateOnly From, DateOnly To)> moves, DateOnly? lockedThrough)
    {
        ArgumentNullException.ThrowIfNull(moves);

        var destinationBySource = new Dictionary<DateOnly, DateOnly>();
        var destinations = new HashSet<DateOnly>();
        bool valid = true;

        // Finish enumerating and disposing the input even after an invalid move.
        foreach (var (from, to) in moves)
        {
            if (!valid)
            {
                continue;
            }

            if (!dates.Contains(from) || (lockedThrough is DateOnly cutoff && (from <= cutoff || to <= cutoff)))
            {
                valid = false;
            }
            else if (destinationBySource.TryAdd(from, to))
            {
                valid = destinations.Add(to);
            }
            else
            {
                valid = destinationBySource[from] == to;
            }
        }

        if (!valid)
        {
            return false;
        }

        // An occupied destination must be vacated by the same batch.
        foreach (var day in destinations)
        {
            if (dates.Contains(day) && !destinationBySource.ContainsKey(day))
            {
                return false;
            }
        }

        dates.ExceptWith(destinationBySource.Keys);
        dates.UnionWith(destinations);
        return true;
    }
}
