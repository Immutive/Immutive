using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using Immutive.StateMachines;
using static Immutive.StateMachines.ExecutionStatus;

internal static class Program
{
    static void Require(bool ok, [CallerArgumentExpression(nameof(ok))] string? message = null)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    static async Task Main(string[] args)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        if (args is ["--crash", var index] && File.Exists("crash-test"))
        {
            await Crash(int.Parse(index));
            throw new InvalidOperationException("Did not reach interruption");
        }
        if (args is ["--recover", var blocked] && File.Exists("crash-test"))
        {
            Recover(int.Parse(blocked));
            return;
        }
        if (args is not ([] or ["--measure"])) throw new ArgumentException("Usage: Isolation [--measure]");
        var root = Directory.CreateDirectory(Path.Join("artifacts", $"isolation-{Guid.NewGuid():N}"));
        try
        {
            if (args.Length == 1)
            {
                await Measure(root.FullName);
                return;
            }
            foreach (int i in new[] { 0, 1 })
            {
                await Gate(root.FullName, i, cancel: false);
                await Gate(root.FullName, i, cancel: true);
            }
            await CancelBefore(root.FullName);
            foreach (var mode in Enum.GetValues<Mode>()) await InterruptBeforeSend(root.FullName, mode);
            CheckDeadline(root.FullName);
            Console.WriteLine("device_count,mode,problem,position,performed,pending,unattempted_pending,unreturned_success");
            foreach (int n in new[] { 1, 2, 8, 32 })
            foreach (var mode in Enum.GetValues<Mode>())
            foreach (int affected in new[] { 0, n - 1 }.Distinct())
            foreach (var problem in new[] { Failure.ThrowBefore, Failure.ThrowAfter, Failure.Lost })
                await CheckReopen(root.FullName, n, mode, affected, problem);
        }
        finally { root.Delete(recursive: true); }
    }

    static string NewFolder(string root) => Directory.CreateDirectory(Path.Join(root, Guid.NewGuid().ToString("N"))).FullName;

    static async Task CheckReopen(string root, int count, Mode mode, int affected, Failure problem)
    {
        string directory = NewFolder(root);
        var device = new Device(count, problem, affected);
        var seen = new ExecutionStatus?[count];
        int returned = 0;
        using (var stores = new Stores(directory, count, mode, device))
            await stores.Dispatch((i, outcome) => { seen[i] = outcome?.Status; returned++; });
        Require(returned == count);

        // Oracle from the public contract. A thrown call aborts only the current chunk.
        // All accepted members have durable intents, including the unattempted suffix.
        int width = mode switch { Mode.Batch => count, Mode.Split => Math.Max(1, count / 2), _ => 1 };
        bool lost = problem == Failure.Lost;
        int pending = 0, unsent = 0, unreturned = 0;
        using var reopened = new Stores(directory, count, mode, device, reopen: true);
        for (int i = 0; i < count; i++)
        {
            bool interrupted = !lost && i / width == affected / width;
            bool skipped = interrupted && i > affected;
            bool review = i == affected || skipped;
            int writes = skipped || (i == affected && problem == Failure.ThrowBefore) ? 0 : 1;
            Require(device.Writes[i] == writes);
            Require(seen[i] == (interrupted ? null : review ? Uncertain : Completed));
            var runner = reopened.Targets[i];
            Require(runner.Current == (review ? new ResourceSnapshot<int>(0, 0, "A") : new ResourceSnapshot<int>(1, 1, null)));
            if (review)
            {
                Require(runner.Execute("B", 0, 1).Status == Busy);
                pending++;
                if (skipped) unsent++;
            }
            else if (interrupted) unreturned++;
            Require(runner.Resume("A").Status == (review ? NeedsReview : Completed));
            Require(device.Writes[i] == writes);
        }
        Console.WriteLine($"{count},{mode},{problem},{affected},{device.Writes.Sum()},{pending},{unsent},{unreturned}");
    }

    static async Task Gate(string root, int blocked, bool cancel)
    {
        string directory = NewFolder(root);
        var port = new Device(2, Failure.Blocked, blocked);
        using var source = new CancellationTokenSource();
        using (var stores = new Stores(directory, 2, Mode.Isolated, port))
        {
            var first = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var dispatch = Consumer.Dispatch(stores.Targets, (i, result) =>
            {
                if (i == blocked) Require(cancel ? result == null : result?.Status == Completed);
                else { Require(result?.Status == Completed); first.SetResult(); }
            }, source.Token);
            try
            {
                await first.Task.WaitAsync(TimeSpan.FromSeconds(10));
                Require(!dispatch.IsCompleted && port.Peak == 2);
                Require(stores.Targets[blocked].Execute("B", 0, 1).Status == Busy);
                Require(stores.Targets[1 - blocked].Execute("B", 1, 1).Status == Completed);
                if (cancel) source.CancelAfter(TimeSpan.FromMilliseconds(1));
                else port.Release.SetResult();
                await dispatch.WaitAsync(TimeSpan.FromSeconds(10));
            }
            finally
            {
                port.Release.TrySetResult();
                await dispatch;
            }
        }
        using var reopened = new Stores(directory, 2, Mode.Isolated, port, reopen: true);
        Require(reopened.Targets[blocked].Resume("A").Status == (cancel ? NeedsReview : Completed));
        Require(reopened.Targets[1 - blocked].Current.Version == 2);
        Require(port.Writes[blocked] == 1 && port.Writes[1 - blocked] == 2);
    }

    static async Task InterruptBeforeSend(string root, Mode mode)
    {
        // Simulate an ambiguous local write response after durable admission, before dispatch.
        string directory = NewFolder(root);
        var port = new Device(2);
        var position = new AsyncLocal<int>();
        using (var stores = new Stores(directory, 2, mode, port))
        {
            IndexedFaults.OnPhase = phase =>
            {
                if (position.Value == 0 && phase is "intent-committed" or "batch-intent-committed")
                    throw new IOException("lost-commit-response");
            };
            try
            {
                await stores.Dispatch((_, _) => { }, i => position.Value = i);
                throw new InvalidOperationException("Missed committed intent.");
            }
            catch (IOException ex) when (ex.Message == "lost-commit-response") { }
            finally { IndexedFaults.OnPhase = null; }
        }
        using var reopened = new Stores(directory, 2, mode, port, reopen: true);
        Require(reopened.Targets[0].Resume("A").Status == NeedsReview);
        var expected = mode switch { Mode.Batch => NeedsReview, Mode.Split => NotFound, _ => Completed };
        Require(reopened.Targets[1].Resume("A").Status == expected);
        Require(port.Writes[0] == 0 && port.Writes[1] == (mode == Mode.Isolated ? 1 : 0));
    }

    static async Task CancelBefore(string root)
    {
        var port = new Device(2);
        using var stores = new Stores(NewFolder(root), 2, Mode.Isolated, port);
        using var source = new CancellationTokenSource();
        source.Cancel();
        await Consumer.Dispatch(stores.Targets, (_, result) => Require(result == null), source.Token);
        Require(stores.Targets.All(r => r.Resume("A").Status == NotFound) && port.Writes.Sum() == 0);
    }

    static async Task Crash(int blocked)
    {
        var device = new Device(2, Failure.Crash, blocked);
        using var stores = new Stores(".", 2, Mode.Isolated, device);
        await Consumer.Dispatch(stores.Targets, (i, result) =>
        {
            Require(i != blocked && result?.Status == Completed && device.Arrived.Task.IsCompleted);
            File.WriteAllText("received", i.ToString());
            Thread.Sleep(Timeout.Infinite);
        });
    }

    static void Recover(int blocked)
    {
        var device = new Device(2);
        using var stores = new Stores(".", 2, Mode.Isolated, device, reopen: true);
        var unresolved = stores.Targets[blocked];
        Require(unresolved.Current == new ResourceSnapshot<int>(0, 0, "A"));
        Require(unresolved.Execute("B", 0, 1).Status == Busy && unresolved.Resume("A").Status == NeedsReview);
        Require(stores.Targets[1 - blocked].Resume("A").Status == Completed);
        Require(device.Writes.Sum() == 0);
        string record = $"effect-{blocked}";
        Require(File.ReadAllText(record) == "A");
        Require(unresolved.Resolve(new(new(blocked.ToString(), "A"), 0, Resolution.Applied, record)).Status == Completed);
        Require(stores.Targets.All(r => r.Current == new ResourceSnapshot<int>(1, 1, null)));
    }

    private sealed class Clock : TimeProvider, IReceiver<int>
    {
        public long Ticks;
        public int Attempts;
        public ReceiverContract Contract => new(ReplaySafety.Deduplicated, TimeSpan.FromSeconds(6));
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch.AddTicks(Ticks);
        public EffectOutcome Apply(RequestKey key, int effect, CancellationToken token) =>
            ++Attempts == 1 ? EffectOutcome.Unknown : EffectOutcome.Confirmed;
        public ValueTask<EffectOutcome> ApplyAsync(RequestKey key, int effect, CancellationToken token) =>
            new(Apply(key, effect, token));
    }

    static void CheckDeadline(string root)
    {
        foreach (long tick in new[] { -1L, TimeSpan.TicksPerSecond - 1, TimeSpan.TicksPerSecond })
        {
            string db = Path.Join(NewFolder(root), "deadline");
            var device = new Clock();
            using (var first = OperationJournal<int, int, int>.CreateIndexed(db, db + ".proof", "0", 0))
                Require(Consumer.Add.Bind(first, device, device).Execute("A", 0, 1).Status == Uncertain);
            device.Ticks = tick;
            using var resumed = OperationJournal<int, int, int>.OpenIndexed(db, db + ".proof", "0", 0);
            bool allowed = tick >= 0 && tick < TimeSpan.TicksPerSecond;
            Require(Consumer.Add.Bind(resumed, device, device).Resume("A").Status == (allowed ? Completed : NeedsReview));
            Require(device.Attempts == (allowed ? 2 : 1));
        }
    }

    static async Task Measure(string root)
    {
        Console.WriteLine("jobs,mode,delay_index,trial,probe,device,commit_us,received_us,next_admitted_us,all_us,bytes,commits,peak");
        foreach (int count in new[] { 1, 2, 8, 32 })
        foreach (int delayed in count == 8 ? new[] { -1, 0, 7 } : new[] { -1 })
        foreach (bool probe in delayed >= 0 ? new[] { false, true } : new[] { false })
        for (int trial = 0; trial <= 6; trial++)
        for (int position = 0; position < 3; position++)
            await Burst(root, count, (Mode)((position + trial) % 3), delayed, probe, trial);
    }

    static async Task Burst(string root, int count, Mode mode, int delayed, bool probe, int trial)
    {
        var device = new Device(count, Failure.Delayed, delayed);
        using var stores = new Stores(NewFolder(root), count, mode, device);
        int width = mode switch { Mode.Batch => count, Mode.Split => Math.Max(1, count / 2), _ => 1 };
        var durable = new long[count];
        var returned = new long[count];
        var current = new AsyncLocal<int>();
        int commits = 0, fast = delayed == 0 ? 1 : 0;
        long admitted = 0;
        IndexedFaults.OnPhase = phase =>
        {
            if (phase.EndsWith("-committed", StringComparison.Ordinal)) Interlocked.Increment(ref commits);
            if (current.Value == -1)
            {
                // The probe uses an ordinary non-batched call. before-intent occurs after admission.
                if (phase == "before-intent") admitted = Stopwatch.GetTimestamp();
            }
            else if (phase is "batch-final-committed" or "final-committed")
                Array.Fill(durable, Stopwatch.GetTimestamp(), current.Value, width);
        };
        long before = GC.GetTotalAllocatedBytes(precise: true);
        long start = Stopwatch.GetTimestamp();
        try
        {
            await stores.Dispatch((i, outcome) =>
            {
                returned[i] = Stopwatch.GetTimestamp();
                Require(outcome?.Status == Completed && outcome?.State == 1);
                if (!probe || i != fast) return;
                int previous = current.Value;
                current.Value = -1;
                Require(stores.Targets[i].Execute("B", 1, 1).Status == Completed);
                current.Value = previous;
            }, i => current.Value = i);
        }
        finally { IndexedFaults.OnPhase = null; }
        long bytes = GC.GetTotalAllocatedBytes(precise: true) - before;
        Require(commits == 2 * (count / width + (probe ? 1 : 0)));
        Require(device.Writes.Sum() == count + (probe ? 1 : 0));
        Require(!probe || admitted >= returned[fast]);
        double Us(long stamp) => Stopwatch.GetElapsedTime(start, stamp).TotalMicroseconds;
        double total = Us(returned.Max());
        for (int i = 0; i < count; i++)
        {
            Require(durable[i] >= start && durable[i] <= returned[i]);
            Require(stores.Targets[i].Current.Version == (probe && i == fast ? 2 : 1));
            if (trial == 0) continue;
            double next = probe && i == fast ? Us(admitted) : 0;
            Console.WriteLine($"{count},{mode},{delayed},{trial},{(probe ? 1 : 0)},{i},{Us(durable[i]):F3},{Us(returned[i]):F3},{next:F3},{total:F3},{bytes},{commits},{device.Peak}");
        }
    }
}
