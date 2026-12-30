#if THREAD_TIME
global using Stopwatch = ThreadClock;
using System.Runtime.InteropServices;

// Linux x86-64 only. Count time scheduled on the calling thread.
static class ThreadClock
{
    [StructLayout(LayoutKind.Sequential)]
    struct Timespec
    {
        public long Seconds;
        public long Nanoseconds;
    }

    [DllImport("libc", SetLastError = true)]
    static extern int clock_gettime(int clockId, out Timespec result);

    public static long GetTimestamp()
    {
        const int CLOCK_THREAD_CPUTIME_ID = 3;
        if (clock_gettime(CLOCK_THREAD_CPUTIME_ID, out var t) != 0)
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastPInvokeError());
        return checked(t.Seconds * 1_000_000_000 + t.Nanoseconds);
    }

    public static TimeSpan GetElapsedTime(long start) => GetElapsedTime(start, GetTimestamp());
    public static TimeSpan GetElapsedTime(long start, long stop) => TimeSpan.FromTicks((stop - start) / 100);
}
#endif
