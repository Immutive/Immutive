using Immutive.Collections;

namespace Reports;

public static class Search
{
    // This report takes either endpoint first. Order them before asking for bounds.
    public static int CountInRange<T>(ISortedSequence<T> source, T a, T b)
    {
        if (source.OrderingComparer.Compare(a, b) > 0) (a, b) = (b, a);
        return source.UpperBound(b) - source.LowerBound(a);
    }

    // Use nominal spacing only when the caller can still supply that guarantee.
    public static bool HasCadence(ISteppedSequence source, double interval) =>
        source.Step == interval;
}
