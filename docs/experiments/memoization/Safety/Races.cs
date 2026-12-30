using System.Runtime.CompilerServices;

internal static partial class Checks
{
    static void Contention()
    {
        var key = new Key(17);
        foreach (string label in new[] { "CWT", "identity", "value" })
        {
            Func<Key,Answer> Lookup(Func<Key,Answer> f)
            {
                if (label == "identity") return Memoization.ByIdentity(f).Get;
                if (label == "value") return ByValue(f);
                var table = new ConditionalWeakTable<Key, Answer>();
                return k => table.GetValue(k, input => f(input));
            }

            // On simultaneous misses distinguish one publication from one execution.
            using var start = new Barrier(4);
            int calls = 0;
            var race = Lookup(k =>
            {
                Interlocked.Increment(ref calls);
                Check(start.SignalAndWait(TimeSpan.FromSeconds(5)));
                return new(k.Id);
            });
            var tasks = Enumerable.Range(0, 4).Select(i => Task.Factory.StartNew(
                () => race(label == "value" ? key with { } : key),
                CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)).ToArray();
            Check(Task.WaitAll(tasks, TimeSpan.FromSeconds(6)));
            var winner = race(key);
            Check(winner.Value == key.Id && tasks.All(t => ReferenceEquals(t.Result, winner)));
            Check(calls == 4);

            int attempts = 0;
            var retry = Lookup(k => ++attempts switch
            {
                1 => throw new IOException(),
                2 => throw new OperationCanceledException(),
                _ => new(k.Id)
            });
            Throws<IOException>(() => retry(key));
            Throws<OperationCanceledException>(() => retry(key));
            Check(retry(key).Value == key.Id && ReferenceEquals(retry(key), retry(key)) && attempts == 3);

            // Older failed miss exits *after* another caller publishes a success.
            using var began = new ManualResetEventSlim();
            using var finish = new ManualResetEventSlim();
            int tries = 0;
            var mixed = Lookup(k =>
            {
                if (Interlocked.Increment(ref tries) == 1)
                {
                    began.Set();
                    Check(finish.Wait(TimeSpan.FromSeconds(5)));
                    throw new IOException();
                }
                return new(k.Id);
            });
            var loser = Task.Run(() => Throws<IOException>(() => mixed(key)));
            Check(began.Wait(TimeSpan.FromSeconds(5)));
            var success = mixed(key);
            finish.Set();
            Check(loser.Wait(TimeSpan.FromSeconds(5)));
            Check(ReferenceEquals(mixed(key), success) && tries == 2 && success.Value == key.Id);

            if (label != "CWT")
            {
                Func<Key,Answer>? recur = null;
                var other = new Key(18);
                int depth = 0;
                bool cyclic = true;
                recur = Lookup(k =>
                {
                    // A removed guard must fail the test without overflowing the process stack.
                    if (++depth > 2) throw new ApplicationException("Undetected recursion");
                    try
                    {
                        if (k.Id == 17) return new Answer(recur!(other).Value + 1);
                        if (cyclic) return recur!(label == "value" ? key with { } : key);
                        return new Answer(k.Id);
                    }
                    finally { depth--; }
                });
                Throws<InvalidOperationException>(() => recur(key));
                cyclic = false;
                Check(recur(key).Value == 19 && recur(other).Value == 18);
            }

            Console.WriteLine($"{label}: simultaneous calls={calls} published=1, retry and late failure passed");
        }

        int lazyCalls = 0;
        var lazy = new Lazy<int>(() => { lazyCalls++; throw new IOException(); });
        Throws<IOException>(() => _ = lazy.Value);
        Throws<IOException>(() => _ = lazy.Value);
        Check(lazyCalls == 1);
        Lazy<int>? recursive = null;
        recursive = new Lazy<int>(() => recursive!.Value);
        Throws<InvalidOperationException>(() => _ = recursive.Value);
        Console.WriteLine("Identity/value rejected recursion and recovered. Lazy pinned failure and rejected recursion.");
    }

    static void EvictionRace()
    {
        using var began = new ManualResetEventSlim();
        using var finish = new ManualResetEventSlim();
        int attempts = 0;
        var read = ByValue<int, Answer>(key =>
        {
            if (Interlocked.Increment(ref attempts) == 1)
            {
                began.Set();
                Check(finish.Wait(TimeSpan.FromSeconds(5)));
            }
            return new(key);
        }, capacity: 1);
        var slow = Task.Run(() => read(1));
        Check(began.Wait(TimeSpan.FromSeconds(5)));
        var first = read(1);
        Check(read(2).Value == 2);
        finish.Set();
        Check(slow.Wait(TimeSpan.FromSeconds(5)));
        var second = read(1);
        Check(first.Value == 1 && second == first && !ReferenceEquals(first, second));
        Check(ReferenceEquals(second, slow.Result) && attempts == 3);
        Console.WriteLine("FIFO: earlier publication evicted before late success, equal answer republished.");
    }
}
