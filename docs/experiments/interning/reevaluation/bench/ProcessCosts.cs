using System.Diagnostics.Tracing;
using System.Runtime.InteropServices;

namespace Replay;

// Linux/glibc, run independently from timing. GCHeapStats counts all process handles.
// mallinfo2 describes the native allocator, not CoreCLR's own mapped regions.
internal sealed class ProcessCosts : EventListener
{
    private int events, handles;

    protected override void OnEventSourceCreated(EventSource source)
    {
        if (source.Name == "Microsoft-Windows-DotNETRuntime")
            EnableEvents(source, EventLevel.Informational, (EventKeywords)1);
    }

    protected override void OnEventWritten(EventWrittenEventArgs data)
    {
        if (data.EventId != 4 || data.PayloadNames?.IndexOf("GCHandleCount") is not int slot || slot < 0) return;
        Volatile.Write(ref handles, Convert.ToInt32(data.Payload![slot]));
        Interlocked.Increment(ref events);
    }

    private int ReadHandles()
    {
        GC.WaitForPendingFinalizers();
        int before = Volatile.Read(ref events);
        Program.Live();
        GC.Collect();
        if (!SpinWait.SpinUntil(() => Volatile.Read(ref events) >= before + 3, 5000))
            throw new TimeoutException("Missing GCHeapStats events.");
        return Volatile.Read(ref handles);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MallInfo
    {
        public nuint Arena, OrdBlks, SmBlks, HBlks, HBlkHd, UsmBlks, FsmBlks, UOrdBlks, FOrdBlks, KeepCost;
    }

    [DllImport("libc", EntryPoint = "mallinfo2")]
    private static extern MallInfo ReadAllocator();

    private static long Native()
    {
        var x = ReadAllocator();
        return checked((long)(x.UOrdBlks + x.HBlkHd));
    }

    private static (long Rss, long Peak) Resident()
    {
        var status = File.ReadAllLines("/proc/self/status");
        long Bytes(string key) => long.Parse(status.Single(s => s.StartsWith(key, StringComparison.Ordinal))
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)[1]) * 1024;
        return (Bytes("VmRSS:"), Bytes("VmHWM:"));
    }

    public static void Measure(Case test, Arm arm, int trial)
    {
        using var listener = new ProcessCosts();
        Work.Run(test with { Gap = 2, Window = 2 }, arm);
        Resident();
        Native();
        listener.ReadHandles();
        int startHandles = listener.ReadHandles();
        long startCommitted = GC.GetGCMemoryInfo().TotalCommittedBytes;
        long startNative = Native();
        var (startRss, startPeak) = Resident();

        var run = Work.Run(test, arm);
        int endHandles = listener.ReadHandles();
        long endCommitted = GC.GetGCMemoryInfo().TotalCommittedBytes;
        long endNative = Native();
        var (endRss, endPeak) = Resident();
        GC.KeepAlive(run);
        Console.WriteLine($"{Environment.Version},{test.Name},{arm},{trial},{startHandles},{endHandles},{startNative},{endNative},{startCommitted},{endCommitted},{startRss},{endRss},{startPeak},{endPeak}");
    }
}
