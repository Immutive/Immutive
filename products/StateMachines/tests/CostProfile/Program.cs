using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using Immutive.StateMachines;
using Immutive.StateMachines.Recovery;
using Entry = Immutive.StateMachines.Recovery.JournalEntry<int, int, int>;

internal static class Program
{
    private readonly record struct Sample(double Milliseconds, long Allocated, long? Retained, long Checksum);

    public static void Main(string[] args)
    {
        if (args is not ([] or ["--smoke"])) throw new ArgumentException("Optional argument: --smoke");
        bool smoke = args.Length != 0;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        Console.WriteLine("case,items,samples,p50_ms,p95_ms,p99_ms,items_per_second,p50_alloc_bytes,p50_retained_bytes,paired_ratio,checksum");
        foreach (int n in smoke ? new[] { 1000 } : new[] { 1000, 100_000, 1_000_000 })
            Stream(n, smoke ? 4 : 100);

        _ = History(100);
        _ = Initialize(1000);
        Report("journal_init", 1000, Enumerable.Range(0, smoke ? 1 : 100).Select(_ => Initialize(1000)).ToArray());
        foreach (int n in smoke ? new[] { 1000 } : new[] { 1000, 10_000, 100_000 })
        {
            var runs = Enumerable.Range(0, smoke ? 1 : 7).Select(_ => History(n)).ToArray();
            Report("journal_build", n, runs.Select(x => x.Build).ToArray());
            Report("journal_rebuild", n, runs.Select(x => x.Rebuild).ToArray());
        }
    }

    private static void Report(string name, int n, Sample[] values, Sample[]? baseline = null)
    {
        static T Percentile<T>(IEnumerable<T> data, double fraction = 0.5)
        {
            var sorted = data.Order().ToArray();
            return sorted[(int)Math.Ceiling(sorted.Length * fraction) - 1];
        }
        var times = values.Select(v => v.Milliseconds);
        var p50 = Percentile(times);
        string Tail(double p) => values.Length < 100 ? "" : Percentile(times, p).ToString("F6");
        long? heap = Percentile(values.Select(v => v.Retained));
        string ratio = baseline == null ? "" :
            Percentile(values.Zip(baseline, (a, b) => a.Milliseconds / b.Milliseconds)).ToString("F4");
        var checksum = values.Select(v => v.Checksum).Distinct().Single();
        Console.WriteLine($"{name},{n},{values.Length},{p50:F6},{Tail(.95)},{Tail(.99)},{n * 1000 / p50:F0}," +
            $"{Percentile(values.Select(v => v.Allocated))},{heap},{ratio},{checksum}");
    }

    private readonly record struct Total(int Count, long Balance);

    private readonly struct Rule : ITransitionRule<Total, int>
    {
        public bool IsValid(Total state) => state.Count >= 0 && state.Balance >= 0;
        public Decision<Total> Decide(Total state, int delta) =>
            delta is < -20 or > 20 ? Decision.Reject("outside range")
                : Decision.Accept(new Total(checked(state.Count + 1), checked(state.Balance + delta)));
    }

    private static readonly Transition<Total, int> Machine = new(default, new Rule().Decide, new Rule().IsValid);

    private static (Total State, string? Error) Hand(Total state, int delta)
    {
        if (state.Count < 0 || state.Balance < 0) return (state, "Invalid source state.");
        if (delta is < -20 or > 20) return (state, "outside range");
        var candidate = new Total(checked(state.Count + 1), checked(state.Balance + delta));
        if (candidate.Count < 0 || candidate.Balance < 0) return (state, "Invalid target state.");
        return (candidate, null);
    }

    private static void Stream(int n, int repetitions)
    {
        var data = Enumerable.Range(0, n).Select(i => i * 17 % 43 - 21).ToArray();
        var expected = default(Total);
        int errors = 0;
        foreach (int delta in data)
        {
            var hand = Hand(expected, delta);
            var step = Machine.Step(expected, delta);
            var fast = new Rule().Step(expected, delta);
            if ((step.State, step.Error) != hand || (fast.State, fast.Error) != hand ||
                step.Accepted != (hand.Error == null) || fast.Accepted != step.Accepted)
                throw new InvalidOperationException($"Stream mismatch at {expected}, {delta}.");
            expected = hand.State;
            if (hand.Error != null) errors++;
        }
        if (errors == 0 || expected.Count + errors != n) throw new InvalidOperationException("Invalid workload.");
        Sample Measure(int method)
        {
            var state = default(Total);
            int rejected = 0;
            long bytes = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            if (method == 0)
                foreach (int delta in data)
                {
                    var step = Hand(state, delta);
                    state = step.State;
                    if (step.Error != null) rejected++;
                }
            else if (method == 1)
                foreach (int delta in data)
                {
                    var step = Machine.Step(state, delta);
                    state = step.State;
                    if (step.Error != null) rejected++;
                }
            else
                foreach (int delta in data)
                {
                    var step = new Rule().Step(state, delta);
                    state = step.State;
                    if (step.Error != null) rejected++;
                }
            double ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
            if (state != expected || rejected != errors) throw new InvalidOperationException("Stream checksum mismatch.");
            return new(ms, bytes, null, ((long)state.Count << 32) + state.Balance);
        }

        var samples = new[] { new Sample[repetitions], new Sample[repetitions], new Sample[repetitions] };
        for (int i = 0; i < 9; i++) _ = Measure(i % 3);
        for (int i = 0; i < repetitions; i++)
        for (int position = 0; position < 3; position++)
        {
            int method = (i / 2 + (i % 2 == 0 ? position : 2 - position)) % 3;
            samples[method][i] = Measure(method);
        }
        Report("hand", n, samples[0]);
        Report("machine_step", n, samples[1], samples[0]);
        Report("struct_step", n, samples[2], samples[0]);
    }

    private sealed class Receiver : IReceiver<int>
    {
        public int Calls;
        public ReceiverContract Contract => default;
        public EffectOutcome Apply(RequestKey key, int effect, CancellationToken token)
        {
            Calls++;
            return EffectOutcome.Confirmed;
        }
        public ValueTask<EffectOutcome> ApplyAsync(RequestKey key, int effect, CancellationToken token) =>
            new(Apply(key, effect, token));
    }

    private static readonly Operation<int, int, int> Counter = new(
        new(0, (state, input) => Decision.Accept(checked(state + input), input), state => state >= 0),
        "counter/1", default, Guarantee.AtMostOnce);

    private static Sample Initialize(int n)
    {
        var receiver = new Receiver();
        long bytes = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        for (int i = 0; i < n; i++)
        {
            using var journal = new OperationJournal<int, int, int>("counter", 0);
            if (Counter.Bind(journal, receiver).Current != new ResourceSnapshot<int>(0, 0, null))
                throw new InvalidOperationException("Unexpected initial snapshot.");
        }
        double ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        return new(ms, GC.GetAllocatedBytesForCurrentThread() - bytes, null, n);
    }

    private static (Sample Build, Sample Rebuild) History(int n)
    {
        var build = Index(n, null, out var entries);
        var rebuild = Index(n, entries, out _);
        return (build, rebuild);
    }

    // Separate frames prevent the first index from being rooted during the second measurement.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Sample Index(int n, List<Entry>? existing, out List<Entry> entries)
    {
        var receiver = new Receiver();
        long heap = GC.GetTotalMemory(true);
        long bytes = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        entries = existing ?? new List<Entry>(2 * n);
        using var journal = new OperationJournal<int, int, int>("counter", 0, entries.Add, existing);
        var owner = Counter.Bind(journal, receiver);
        if (existing == null)
            for (int i = 0; i < n; i++)
                if (owner.Execute(i.ToString(), i, 1).Status != ExecutionStatus.Completed)
                    throw new InvalidOperationException("Record rejected.");
        double ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
        heap = GC.GetTotalMemory(true) - heap;

        long checksum = 0;
        for (int i = 0; i < n; i++)
        {
            var receipt = owner.Resume(entries[2 * i].Key.RequestId);
            if (receipt.Status != ExecutionStatus.Completed || receipt.State != i + 1)
                throw new InvalidOperationException($"Lost receipt {i}.");
            checksum += receipt.State;
        }
        if (owner.Current != new ResourceSnapshot<int>(n, n, null) || entries.Count != 2 * n ||
            checksum != (long)n * (n + 1) / 2 || receiver.Calls != (existing == null ? n : 0))
            throw new InvalidOperationException("Receipt replay changed the latest state, history or effect count.");
        return new(ms, bytes, heap, checksum);
    }
}
