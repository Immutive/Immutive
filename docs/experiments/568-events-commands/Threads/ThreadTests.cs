using System.Collections.Concurrent;

namespace Trial;

internal static class ThreadTests
{
    private enum Kind { Accept, Reject, Snapshot, Read }
    private readonly record struct Call(int Start, int End, Kind Kind, long Version, int Balance,
        int Amount = 0, string? Error = null);

    public static async Task Run()
    {
        // A snapshot of zero can overlap the first deposit, but cannot start after it returns.
        Call deposit = new(1, 3, Kind.Accept, 1, 1, 1), snapshot = new(2, 4, Kind.Snapshot, 0, 0);
        Call receipt = new(5, 6, Kind.Read, 1, 1, 1);
        Check(Linearizable([deposit, snapshot, receipt]), "checker rejected overlap");
        Check(!Linearizable([deposit with { End = 2 }, snapshot with { Start = 3 }, receipt]),
            "checker admitted a stale snapshot");
        Check(Linearizable([deposit with { End = 2 }, new(3, 4, Kind.Accept, 2, 3, 2),
            new(6, 7, Kind.Read, 2, 3, 2), receipt with { End = 8 }]), "checker rejected overlapping reads");
        Check(!Linearizable([deposit with { End = 2 }, new(3, 4, Kind.Accept, 2, 3, 2),
            new(5, 6, Kind.Read, 2, 3, 2), receipt with { Start = 7, End = 8 }]), "checker admitted FIFO inversion");

        const int workers = 4, rounds = 64;
        var machine = new Machine<int, int, int>(0, (balance, amount) =>
        {
            int next = balance + amount;
            if (next < 0) return Transition<int, int>.Reject("insufficient funds");
            return amount > 0 ? new Transition<int, int>(next, amount, next) : new Transition<int, int>(next);
        });
        var account = machine.CreateInstance();
        var log = new ConcurrentQueue<Call>();
        int clock = 0;
        int Mark() => Interlocked.Increment(ref clock);

        void Post(int amount)
        {
            int start = Mark();
            var result = account.Handle(amount);
            log.Enqueue(new(start, Mark(), result.Accepted ? Kind.Accept : Kind.Reject, result.Version,
                result.State, amount, result.Error));
        }

        void Observe()
        {
            int start = Mark();
            var value = account.Snapshot;
            log.Enqueue(new(start, Mark(), Kind.Snapshot, value.Version, value.State));
        }

        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var token = deadline.Token;
        using var release = new ManualResetEventSlim();
        var paused = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task Consume(int count, bool pause = false)
        {
            for (int i = 0; i < count; i++)
            {
                int start = Mark();
                var batch = await account.ReadAsync(token);
                int end = Mark();
                Check(batch.Commands.Length == 2, "split or empty deposit batch");
                log.Enqueue(new(start, end, Kind.Read, batch.Version, batch.Commands[1], batch.Commands[0]));
                Observe();
                if (pause)
                {
                    paused.SetResult();
                    release.Wait(token);
                }
            }
        }

        Task StartWorker(Action work) =>
            Task.Factory.StartNew(work, token, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        using var barrier = new Barrier(workers);
        var stalled = Consume(1, pause: true);
        try
        {
            await Task.WhenAll(StartWorker(() => Post(1)), paused.Task).WaitAsync(token);
            var readers = Enumerable.Range(0, workers).Select(_ => Consume(rounds)).ToArray();
            var writers = Enumerable.Range(0, workers).Select(id => StartWorker(() =>
            {
                for (int i = 0; i < rounds; i++)
                {
                    barrier.SignalAndWait(token);
                    int amount = 2 + i * workers + id;
                    Post(amount);
                    Post(i % 8 == 0 ? -1_000_000 : -(amount + 16));
                    Observe();
                }
            }));
            await Task.WhenAll(writers.Concat(readers)).WaitAsync(token);
            Check(!stalled.IsCompleted && !account.TryRead(out _), "stalled reader escaped or a batch remained");
            Observe();
        }
        finally
        {
            release.Set();
            await stalled.WaitAsync(token);
        }

        var calls = log.ToArray();
        Check(calls.Length == workers * rounds * 5 + 4 && Linearizable(calls), "no legal sequential history");
        Console.WriteLine($"Threads: {calls.Length} calls, {workers * rounds + 1} batches, " +
            "one paused reader, stale snapshot and FIFO inversion detected.");
    }

    // A call must fit between its two marks. Versioned updates fix the order of all
    // changes. Snapshots and rejections belong between changes, reads follow their
    // deposits in FIFO order. Overlapping readers may return in either order.
    private static bool Linearizable(Call[] calls)
    {
        int n = calls.Length;
        var ids = Enumerable.Range(0, n);
        var changes = ids.Where(i => calls[i].Kind == Kind.Accept).OrderBy(i => calls[i].Version).ToArray();
        var edges = Enumerable.Range(0, 3 * n).Select(_ => new List<int>()).ToArray();
        var incoming = new int[edges.Length];
        void Before(int a, int b) { edges[a].Add(b); incoming[b]++; }
        for (int t = n; t < edges.Length - 1; t++) Before(t, t + 1);
        foreach (int i in ids)
        {
            var call = calls[i];
            Before(n + call.Start - 1, i);
            Before(i, n + call.End - 1);
            if (call.Version < 0 || call.Version > changes.Length) return false;
            int v = (int)call.Version;
            if (v > 0 && call.Kind != Kind.Accept) Before(changes[v - 1], i);
            if (v < changes.Length && call.Kind != Kind.Read) Before(i, changes[v]);
        }
        int previous = -1;
        foreach (int i in ids.Where(i => calls[i].Kind == Kind.Read).OrderBy(i => calls[i].Version))
        {
            if (previous >= 0) Before(previous, i);
            previous = i;
        }

        // Replay a topological order against a separate account and a single receipt queue.
        var ready = new Queue<int>(Enumerable.Range(0, edges.Length).Where(i => incoming[i] == 0));
        var receipts = new Queue<(long Version, int Amount, int Balance)>();
        int balance = 0, visited = 0;
        long version = 0;
        while (ready.TryDequeue(out int i))
        {
            visited++;
            foreach (int successor in edges[i])
                if (--incoming[successor] == 0) ready.Enqueue(successor);
            if (i >= n) continue;
            var c = calls[i];
            if (c.Kind == Kind.Read)
            {
                if (!receipts.TryDequeue(out var expected) || expected != (c.Version, c.Amount, c.Balance))
                    return false;
                continue;
            }
            if (c.Kind != Kind.Snapshot)
            {
                bool allowed = c.Amount >= -balance;
                if (allowed != (c.Kind == Kind.Accept) || c.Error != (allowed ? null : "insufficient funds"))
                    return false;
                if (allowed)
                {
                    version++;
                    balance += c.Amount;
                    if (c.Amount > 0) receipts.Enqueue((version, c.Amount, balance));
                }
            }
            if (c.Version != version || c.Balance != balance) return false;
        }
        return visited == edges.Length && receipts.Count == 0;
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
