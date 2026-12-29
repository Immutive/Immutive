using System.Diagnostics;

internal static class Timing
{
    public static double Median<T>(Func<T> run, int iterations = 1)
    {
        T result = run();
        double[] samples = new double[7];
        for (int i = 0; i < samples.Length; i++)
        {
            long start = Stopwatch.GetTimestamp();
            for (int j = 0; j < iterations; j++) result = run();
            samples[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds / iterations;
            GC.KeepAlive(result);
        }
        Array.Sort(samples);
        return samples[samples.Length / 2];
    }
}
