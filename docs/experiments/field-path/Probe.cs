namespace Immutive.StructuralView.Editing;

// Per-process counters. These checks are synchronous, including within async callers.
internal static class FieldProbe
{
    internal static long Calls, Hits, FieldPathCalls, Bytes;

    static FieldProbe() => AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        Console.WriteLine($"field-path {Calls} {Hits} {FieldPathCalls} {Bytes}");

    internal static Sample Enter()
    {
        Interlocked.Increment(ref Calls);
        return new(GC.GetAllocatedBytesForCurrentThread());
    }

    internal readonly struct Sample(long start) : IDisposable
    {
        public void Dispose() => Interlocked.Add(ref Bytes, GC.GetAllocatedBytesForCurrentThread() - start);
    }
}
