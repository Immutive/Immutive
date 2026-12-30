using System.Diagnostics;

namespace FactorySimulator;

internal static class Probe
{
    internal static bool Indexed = false;
    internal static double Initial = 0, Edit, Validation, Calculation, Construction;
    internal static string Cost => FormattableString.Invariant($"{(Indexed ? 1 : 0)},{Initial:F4},{Edit:F4},{Validation:F4},{Calculation:F4},{Construction:F4}");
    internal static long Start() => Stopwatch.GetTimestamp();
    internal static double Elapsed(long begin) => Stopwatch.GetElapsedTime(begin).TotalMilliseconds;
    internal static void Reset() => Edit = Validation = Calculation = Construction = 0;

    internal static IReadOnlyList<Problem> Validate(Draft draft)
    {
        var begin = Start();
        var value = Trial.Validate(draft);
        Validation = Elapsed(begin);
        return value;
    }

    internal static Result Calculate(Draft draft)
    {
        var begin = Start();
        var value = Trial.Calculate(draft);
        Calculation = Elapsed(begin);
        return value;
    }

    internal static Factory Build(Draft draft)
    {
        var begin = Start();
        var value = Factory.Build(draft);
        Construction = Elapsed(begin);
        return value;
    }
}
