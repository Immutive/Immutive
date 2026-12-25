using Interning;

static partial class Program
{
    private static void Race(int count, Action<int> action)
    {
        using var start = new Barrier(count);
        var workers = Enumerable.Range(0, count).Select(i => Task.Factory.StartNew(() =>
        {
            if (!start.SignalAndWait(TimeSpan.FromSeconds(15))) throw new TimeoutException();
            action(i);
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)).ToArray();
        if (!Task.WaitAll(workers, TimeSpan.FromSeconds(30))) throw new TimeoutException("Race blocked.");
    }

    private static void DefaultInitialization()
    {
        var first = new InterningContext[8];
        Race(first.Length, i => first[i] = InterningContext.DefaultWeak);
        Check(first.All(c => ReferenceEquals(c, InterningContext.DefaultWeak)));
    }

    private static void ConcurrentMiss()
    {
        foreach (var context in Contexts())
        {
            const int count = 8;
            using var building = new Barrier(count, _ =>
            {
                Collect();
                context.Trim(); // Empty pool, in-flight builders.
            });
            var results = new Probe[count];
            Race(count, i => results[i] = context.GetOrAdd<Probe, Probe.Key>(
                new(700, building: building)));
            Check(results.All(x => ReferenceEquals(x, context.Intern(new Probe(700)))));

            // Publish a winner between the miss and a malformed builder's return.
            var published = new Probe(701);
            using var late = new Barrier(1, _ => context.Intern(published));
            Throws<InvalidOperationException>(() => context.GetOrAdd<Probe, Probe.Key>(
                new(701, fault: Probe.Fault.Wrong, building: late)));
            Check(ReferenceEquals(published, context.Intern(new Probe(701))));
        }
    }

    private readonly record struct Call(int Start, int End, Probe Input, Probe Result, Pair Parent);

    private static void ConcurrentHistory()
    {
        const int rounds = 128;
        foreach (int threads in new[] { 1, 2, 8, 32 })
        foreach (var context in Contexts())
        {
            var history = new Call[threads * rounds];
            int clock = 0;
            Race(threads, worker =>
            {
                for (int round = 0; round < rounds; round++)
                {
                    int k = (round + worker) % 64;
                    // First 32 keys collide, the other 32 have distinct hashes.
                    int number = k + 1000 + threads * rounds;
                    var input = new Probe(k < 32 ? -number : number);
                    int start = Interlocked.Increment(ref clock);
                    var result = context.Intern(input);
                    int end = Interlocked.Increment(ref clock);
                    var parent = context.Intern(new Pair(new Probe(input.Number), new Probe(input.Number)));
                    history[worker * rounds + round] = new(start, end, input, result, parent);
                    if (worker == 0 && round % 32 == 0) Collect();
                    if ((round + worker) % 16 == 0) context.Trim();
                }
            });

            // Independent first-insertion model. All returns are rooted, so each
            // key can have only one winner. Its call must begin no later than
            // the first completed call for that key (otherwise no legal order).
            var model = new Dictionary<int, Probe>();
            foreach (var group in history.GroupBy(c => c.Input.Number))
            {
                var winner = group.First().Result;
                var creation = group.Single(c => ReferenceEquals(c.Input, winner));
                Check(creation.Start < group.Min(c => c.End));
                model.Add(group.Key, creation.Input);
            }
            Check(model.Count == 64);
            var parents = new Dictionary<int, Pair>();
            foreach (var call in history)
            {
                var expected = model[call.Input.Number];
                Check(ReferenceEquals(expected, call.Result));
                Check(ReferenceEquals(expected, call.Parent.Left) && ReferenceEquals(expected, call.Parent.Right));
                parents.TryAdd(call.Input.Number, call.Parent);
                Check(ReferenceEquals(parents[call.Input.Number], call.Parent));
            }
            GC.KeepAlive(history);
        }
    }
}
