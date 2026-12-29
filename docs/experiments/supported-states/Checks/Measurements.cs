using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace Supported;

internal static class Measurements
{
    private const int Jobs = 50_000;

    public static void Run()
    {
        Console.WriteLine("case,path,sample,hand_ns,shared_ns,steps_ns,hand_bytes,shared_bytes,steps_bytes,checksum");
        Measure(Fixtures.Edit);
        Measure(Fixtures.Device);
        Measure(Fixtures.Import);
        Measure(Fixtures.Report);
    }

    private static void Measure<S, I, E>(Example<S, I, E> job)
        where S : struct where I : struct where E : struct
    {
        foreach (bool lost in new[] { false, true })
        {
            var a = Hand(job, 1, lost);
            var b = Shared(job, 1, lost);
            if (a != b || a != Steps(job, 1, lost) || a.Saved.Stage != Stage.Done || a.Writes != 1 ||
                !EqualityComparer<S>.Default.Equals(a.Saved.Current, job.Expected) ||
                !EqualityComparer<E>.Default.Equals(a.Last, job.Effect))
                throw new InvalidOperationException("Comparison requires identical outcomes");

            (double Time, long Bytes, long Checksum) Batch(int method)
            {
                long score = 0;
                long before = GC.GetAllocatedBytesForCurrentThread();
                long start = Stopwatch.GetTimestamp();
                for (int i = 1; i <= Jobs; i++)
                {
                    var port = method switch
                    {
                        0 => Hand(job, i, lost),
                        1 => Shared(job, i, lost),
                        _ => Steps(job, i, lost)
                    };
                    score += port.ExternalKey + port.Writes + (int)port.Saved.Stage;
                }
                double ns = Stopwatch.GetElapsedTime(start).TotalNanoseconds;
                long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
                if (score != (long)Jobs * (Jobs + 1) / 2 + Jobs * (1 + (int)Stage.Done))
                    throw new InvalidOperationException("Checksum");
                return (ns / Jobs, bytes, score);
            }

            var samples = new (double Time, long Bytes, long Checksum)[3];
            for (int i = -3; i < 15; i++)
            {
                for (int k = 0; k < 3; k++)
                {
                    int method = (i + 3 + k) % 3;
                    samples[method] = Batch(method);
                }
                if (i < 0) continue;
                var (h, s, t) = (samples[0], samples[1], samples[2]);
                Console.WriteLine(FormattableString.Invariant(
                    $"{job.Name},{(lost ? "recovery" : "normal")},{i},{h.Time:F3},{s.Time:F3},{t.Time:F3},{h.Bytes},{s.Bytes},{t.Bytes},{h.Checksum}"));
            }
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static MemoryPort<S, I, E> Shared<S, I, E>(Example<S, I, E> job, long key, bool lost)
        where S : struct where I : struct where E : struct
    {
        var port = new MemoryPort<S, I, E>(true, lost);
        var result = Work<S, I, E>.RunNew(ref port, key, job.Initial, job.Input, job.Decide, Guarantee.Keyed);
        if (result.Error != null) throw new InvalidOperationException();
        if (result.Status == Phase.Uncertain)
            Work<S, I, E>.Resume(ref port, port.Saved);
        return port;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static MemoryPort<S, I, E> Steps<S, I, E>(Example<S, I, E> job, long key, bool lost)
        where S : struct where I : struct where E : struct
    {
        var port = new MemoryPort<S, I, E>(true, lost);
        var lane = new Lane<S, I, E>();
        if (lane.Accept(ref port, key, job.Initial, job.Input, job.Decide, Guarantee.Keyed) != null)
            throw new InvalidOperationException();
        if (lane.Run(ref port) == Phase.Uncertain)
        {
            lane = new(port.Saved);
            lane.Run(ref port);
        }
        return port;
    }

    // Direct code for the exact workload: a fresh key, durable deduplication,
    // with or without one lost receipt. Same rule and same three journal writes.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static MemoryPort<S, I, E> Hand<S, I, E>(Example<S, I, E> job, long key, bool lost)
        where S : struct where I : struct where E : struct
    {
        var port = new MemoryPort<S, I, E>(true, lost);
        if (key <= 0) throw new InvalidOperationException();
        var (next, effect, error) = job.Decide(job.Initial, job.Input);
        if (error != null) throw new InvalidOperationException();
        var journal = new Journal<S, I, E>(key, job.Input, job.Initial, next, effect, Guarantee.Keyed, Stage.Ready);
        port.Save(journal);
        journal = journal with { Stage = Stage.Armed };
        port.Save(journal);
        if (!port.Apply(journal.Key, journal.Effect))
        {
            journal = port.Saved;
            if (journal.Stage != Stage.Armed || journal.Guarantee != Guarantee.Keyed)
                throw new InvalidOperationException();
            if (!port.Apply(journal.Key, journal.Effect)) return port;
        }
        port.Save(journal with { Stage = Stage.Done });
        return port;
    }
}
