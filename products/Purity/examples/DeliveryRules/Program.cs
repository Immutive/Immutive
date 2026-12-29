using System.Collections.Immutable;
using Immutive.Purity;

[assembly: PureByDefault]

var day = new DateOnly(2028, 2, 29);
var jobs = ImmutableArray.Create(new Delivery(day, 3), new Delivery(day.AddDays(1), 4),
                                 new Delivery(day, 2));
Console.WriteLine($"Today: {Dispatch.Parcels(jobs, day)} parcels");
Console.WriteLine($"Label: {Dispatch.Label(jobs, 1)}");
Console.WriteLine($"Missing: {Dispatch.Label(jobs, 3)}");

public readonly record struct Delivery(DateOnly Day, int Boxes);

public static class Dispatch
{
    public static TResult Apply<T, TResult>(T item, Func<T, TResult> transform) => transform(item);

    public static long Parcels(ImmutableArray<Delivery> jobs, DateOnly day) =>
        jobs.IsDefault ? 0L : jobs.Where(job => job.Day == day)
            .Select(job => Apply(job.Boxes, static n => (long)n * 2))
            .Aggregate(0L, (total, count) => total + count);

    public static string Label(ImmutableArray<Delivery> jobs, int index)
    {
        if (jobs.IsDefault || index < 0 || index >= jobs.Length) return "missing";
        return jobs[index].Boxes switch { <= 0 => "empty", 1 => "single", _ => "batch" };
    }
}
