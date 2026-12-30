using System.Diagnostics;

namespace Probe;

internal static class Impact
{
#if IMPACT_SUITE
    static Impact() => AppDomain.CurrentDomain.ProcessExit += (_,_) => Flush("suite");
#endif
    private static readonly SortedDictionary<string,long> Tallies = new();

    [Conditional("IMPACT_TRACE")]
    internal static void Count(string name, int value = 1)
    {
        lock (Tallies) Tallies[name] = Tallies.GetValueOrDefault(name) + value;
    }

    [Conditional("IMPACT_TRACE")]
    internal static void Flush(string name)
    {
        foreach (var (key, value) in Tallies)
            Console.WriteLine($"count {name} {key} {value}");
        Tallies.Clear();
    }
}
