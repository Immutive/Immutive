using System.Diagnostics;
using System.Globalization;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
var arms = Enum.GetValues<Arm>();
bool smoke = args is ["--smoke"];
if (!smoke && args.Length != 0) throw new ArgumentException("Expected --smoke or no arguments.");
Console.WriteLine("runtime,case,reusePct,passes,keys,keyChars,resultChars,threads,arm,trial,order,n,evaluations,saved,errors,nsPerOp,bytesPerOp,gen0,gen1,gen2,pauseUs,checksum");
foreach (var work in Work.Cases())
{
    var trace = work.Trace();
    var expected = trace.Indices.Select(i =>
        work.Name == "failure" ? default : work.Compute(new(trace.Texts[i]))).ToArray();
    long checksum = expected.Sum(x => (long)x.Score);

    // Verify every result independently of the timed trials. Warm the timed path too.
    foreach (var arm in arms)
    {
        var verify = new Batch(work, arm, trace);
        verify.Check(expected);
        new Batch(work, arm, trace).Measure(-1, 0, checksum);
    }

    for (int trial = 0; trial < (smoke ? 1 : 20); trial++)
        for (int order = 0; order < arms.Length; order++)
        {
            int step = trial % 2 == 0 ? order : arms.Length - 1 - order;
            var arm = arms[(trial / 2 + step) % arms.Length];
            new Batch(work, arm, trace).Measure(trial, order, checksum);
        }
}

internal sealed class Batch
{
    private readonly Work work;
    private readonly Arm arm;
    private readonly Row[] input;
    private readonly Row[] pool;
    private readonly Func<Row, Projection>? get;

    public Batch(Work work, Arm arm, (int[] Indices, string[] Texts) trace)
    {
        this.work = work;
        this.arm = arm;
        pool = trace.Texts.Take(work.Keys).Select(s => new Row(s)).ToArray();
        var rows = trace.Texts.Select(s => new Row(s)).ToArray();
        input = trace.Indices.Select(i => work.Name == "reload" ? new Row(new string(trace.Texts[i].AsSpan()))
            : i < pool.Length ? pool[i] : rows[i]).ToArray();
        if (work.Name == "first") return;
        get = Methods.Create(arm, work);
        if (work.Name is not ("failure" or "race"))
            foreach (var key in pool) get(key);
    }

    public void Check(Projection[] expected)
    {
        for (int i = 0; i < input.Length; i++)
        {
            try
            {
                var value = (get ?? Methods.Create(arm, work))(input[i]);
                if (work.Name == "failure" || !value.Equals(expected[i]))
                    throw new InvalidOperationException($"Oracle mismatch: {arm} {work} {i}");
            }
            catch (FormatException) when (work.Name == "failure") { }
        }
    }

    private readonly record struct Stats(long Bytes, long Sum, int Calls, int Errors);

    private Stats Run(int worker)
    {
        int count = input.Length / work.Threads;
        int start = worker * count;
        long sum = 0;
        int errors = 0;
        Work.Evaluations = 0;
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = start; i < start + count; i++)
        {
            try { sum += (get ?? Methods.Create(arm, work))(input[i]).Score; }
            catch (FormatException) { ++errors; }
        }
        return new(GC.GetAllocatedBytesForCurrentThread() - before, sum, Work.Evaluations, errors);
    }

    public void Measure(int trial, int order, long checksum)
    {
        int n = input.Length;
        int workers = work.Threads;
        var results = new Stats[workers];
        using var ready = new CountdownEvent(workers - 1);
        using var gate = new ManualResetEventSlim();
        var threads = new Thread[workers - 1];
        for (int i = 1; i < workers; i++)
        {
            int worker = i;
            var thread = new Thread(() =>
            {
                ready.Signal();
                gate.Wait();
                results[worker] = Run(worker);
            });
            threads[i - 1] = thread;
            thread.Start();
        }
        ready.Wait();
        int a = GC.CollectionCount(0), b = GC.CollectionCount(1), c = GC.CollectionCount(2);
        var pause = GC.GetTotalPauseDuration();
        long begin = Stopwatch.GetTimestamp();
        if (workers > 1) gate.Set();
        results[0] = Run(0);
        foreach (var thread in threads) thread.Join();
        double ns = Stopwatch.GetElapsedTime(begin).TotalNanoseconds / n;
        double us = (GC.GetTotalPauseDuration() - pause).TotalMicroseconds;
        int g0 = GC.CollectionCount(0) - a, g1 = GC.CollectionCount(1) - b, g2 = GC.CollectionCount(2) - c;
        GC.KeepAlive(pool);
        GC.KeepAlive(this);
        long sum = results.Sum(s => s.Sum);
        int calls = results.Sum(s => s.Calls), errors = results.Sum(s => s.Errors);
        double bytes = results.Sum(s => s.Bytes) / (double)n;
        if (sum != checksum || errors != (work.Name == "failure" ? n : 0))
            throw new InvalidOperationException($"Batch mismatch: {arm} {work}");
        if (trial >= 0)
            Console.WriteLine($"{Environment.Version},{work.Name},{work.Reuse},{work.Passes},{work.Keys},{work.Width},{work.Output},{workers},{arm},{trial},{order},{n},{calls},{n - calls},{errors},{ns:F3},{bytes:F3},{g0},{g1},{g2},{us:F1},{sum}");
    }
}
