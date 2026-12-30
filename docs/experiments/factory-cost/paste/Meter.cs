#pragma warning disable CS1591
using System.Diagnostics;
public enum Phase { Convert, Draft, Validate, Model, Calculate, Schema }
public static class Meter
{
    public static readonly long[] Ticks = new long[6];
    public static readonly int[] Calls = new int[6];
    public static long SchemaBytes;
    public static void Clear() { SchemaBytes = 0; Array.Clear(Ticks); Array.Clear(Calls); }
    public static Scope Time(Phase phase) => new((int)phase, Stopwatch.GetTimestamp(), phase == Phase.Schema ? GC.GetAllocatedBytesForCurrentThread() : 0);
    public readonly struct Scope(int index, long start, long bytes) : IDisposable
    {
        public void Dispose()
        {
            Ticks[index] += Stopwatch.GetTimestamp() - start;
            Calls[index]++;
            if (index == (int)Phase.Schema) SchemaBytes += GC.GetAllocatedBytesForCurrentThread() - bytes;
        }
    }
}
