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

    private void CopyDatesTo(HolidayCalendar clone) => clone.excludedDays.UnionWith(excludedDays);
}
