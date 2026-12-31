using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using Immutive.StateMachines;
using Immutive.StateMachines.Recovery;
using Group = Immutive.StateMachines.Recovery.IndependentGroup<int, int, int>;

internal static class Program
{
    private static readonly Operation<int, int, int> Increment = new(
        new(0, (state, delta) => Decision.Accept(state + delta, delta), s => s >= 0),
        "increment/v1", new(TimeSpan.Zero, null, false), Guarantee.AtMostOnce);

    private static void Require(bool valid, [CallerArgumentExpression(nameof(valid))] string? message = null)
    {
        if (!valid) throw new InvalidOperationException(message);
    }

    private static void Main(string[] args)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        if (args.Length > 2 || args.Length > 0 && args[0] != "--measure")
            throw new ArgumentException("Usage: GroupCost [--measure [existing-directory]]");
        var root = args.Length == 2 ? Path.GetFullPath(args[1]) : Path.GetTempPath();
        if (!Directory.Exists(root)) throw new DirectoryNotFoundException(root);
        var dir = Directory.CreateDirectory(Path.Combine(root, $"group-cost-{Guid.NewGuid():N}"));
        try
        {
            bool measure = args.Length > 0;
            if (measure)
                Console.WriteLine("jobs,slow_last_ms,trial,position,mode,width,job,wait_us,commits_at_return,burst_us,burst_B,commits,calls");
            foreach (var (jobs, delay) in new[] { (1, 0), (2, 0), (8, 0), (32, 0), (8, 50) })
            {
                // Width 0 invokes the original single-resource API once per job.
                int[] widths = (jobs, delay) switch
                {
                    (32, 0) => [0, 8, 32],
                    (8, 50) => [0, 4, 8],
                    _ => [0, jobs]
                };
                for (int trial = 0; trial <= (measure ? 42 : 0); trial++)
                {
                    for (int i = 0; i < widths.Length; i++)
                        Run(dir.FullName, jobs, delay, trial, i + 1, widths[(i + trial) % widths.Length]);
                }
            }
            if (!measure) Console.WriteLine("Group commits, dispatch order, results and historical lookups passed.");
        }
        finally
        {
            IndexedFaults.OnPhase = null;
            dir.Delete(true);
        }
    }

    private static void Run(string dir, int jobs, int delay, int trial, int position, int width)
    {
        string path = Path.Combine(dir, $"{jobs}-{delay}-{trial}-{position}.db");
        var requests = Enumerable.Range(0, jobs).Select(i =>
            new Submission<int>($"r{i:D2}", "job", 0, i + 1)).ToArray();
        var initial = requests.ToDictionary(r => r.ResourceId, _ => 0, StringComparer.Ordinal);
        var port = new Device(requests, delay);
        using var group = Group.Create(path, path + ".witness", initial, Increment, port);

        // Request construction, store setup and observation buffers are outside the timer.
        // Include the actual returned arrays. A grouped call makes all its results observable
        // at one instant, even if the receiver completed the first physical effect earlier.
        var chunks = width > 0 ? requests.Chunk(width).ToArray() : [];
        int calls = width > 0 ? chunks.Length : jobs;
        int stride = Math.Max(1, width);
        var returned = new long[calls];
        var counts = new int[calls];
        var singles = new Execution<int>[jobs];
        var batches = new Execution<int>[calls][];
        IndexedFaults.OnPhase = port.Observe;
        long allocation = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        for (int i = 0; i < calls; i++)
        {
            if (width == 0)
            {
                var r = requests[i];
                singles[i] = group.For(r.ResourceId).Execute(r.RequestId, r.ExpectedVersion, r.Input);
            }
            else batches[i] = group.Execute(chunks[i]);
            returned[i] = Stopwatch.GetTimestamp();
            counts[i] = port.Commits;
        }
        long bytes = GC.GetAllocatedBytesForCurrentThread() - allocation;
        IndexedFaults.OnPhase = null;
        Require(port.Commits == 2 * calls && port.Calls == jobs);
        Require(counts.Select((v, i) => v == 2 * (i + 1)).All(x => x));
        Require(width == 0 || batches.All(b => b.Length == width));
        var burstUs = Stopwatch.GetElapsedTime(start, returned[^1]).TotalMicroseconds;
        string mode = width == 0 ? "serial" : width == jobs ? "all" : "split";
        for (int j = 0; j < jobs; j++)
        {
            var r = requests[j];
            var app = group.For(r.ResourceId);
            var result = width == 0 ? singles[j] : batches[j / width][j % width];
            Require(result.Status == ExecutionStatus.Completed && result.State == r.Input);
            Require(app.Current == new ResourceSnapshot<int>(1, r.Input, null));
            var old = app.Resume(r.RequestId);
            Require(old.Status == ExecutionStatus.Completed && old.State == r.Input && port.Calls == jobs);
            if (trial == 0) continue;
            int call = j / stride;
            var wait = Stopwatch.GetElapsedTime(start, returned[call]).TotalMicroseconds;
            Console.WriteLine($"{jobs},{delay},{trial},{position},{mode},{width},{j + 1},{wait:F3},{counts[call]},{burstUs:F3},{bytes},{port.Commits},{port.Calls}");
        }
    }

    private sealed class Device(Submission<int>[] requests, int delay) : IReceiver<int>
    {
        public ReceiverContract Contract => new(ReplaySafety.None);
        internal int Calls, Commits;

        internal void Observe(string phase)
        {
            if (phase.EndsWith("-committed", StringComparison.Ordinal)) Commits++;
        }

        public EffectOutcome Apply(RequestKey key, int delta, CancellationToken token)
        {
            // One intent commit must be visible before dispatch. No final commit can
            // happen for this chunk until all its effects have been attempted.
            Require((Commits & 1) == 1);
            var expected = requests[Calls++];
            Require(key == new RequestKey(expected.ResourceId, expected.RequestId) && delta == expected.Input);
            if (Calls == requests.Length && delay != 0) Thread.Sleep(delay);
            return EffectOutcome.Confirmed;
        }

        public ValueTask<EffectOutcome> ApplyAsync(RequestKey key, int effect, CancellationToken token) =>
            throw new NotSupportedException();
    }
}
