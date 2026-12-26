namespace P4a;

internal static partial class Depth
{
    // Each model has exactly one such rule, called once by its generated TryCreate.
    internal static int Calls;
    internal static Exception? Failure;
    internal static bool Test(int value, int limit)
    {
        Calls++;
        if (limit == 4 && Failure != null) throw Failure;
        return value >= 0 && value <= limit;
    }
}
