using Immutive.Memoization;

static partial class Program
{
    static void Retry(bool byValue)
    {
        var a = new Key(1);
        var b = new Key(2);
        var c = new Key(3);
        var error = new IOException();
        int attempts = 0;
        var token = new CancellationToken(canceled: true);
        var read = Lookup<Result>(byValue, k =>
        {
            if (k == c)
            {
                if (++attempts == 1) throw error;
                if (attempts == 2) throw new OperationCanceledException(token);
            }
            return new(k.Id);
        });

        var first = read(a);
        var second = read(b);
        Check(ReferenceEquals(Throws<IOException>(() => read(c)), error));
        Check(Throws<OperationCanceledException>(() => read(c)).CancellationToken == token);
        Check(ReferenceEquals(first, read(a)) && ReferenceEquals(second, read(b)));
        Check(read(c).Value == c.Id && ReferenceEquals(read(c), read(c)) && attempts == 3);
        Check(ReferenceEquals(first, read(a)) == !byValue);
    }

    static void Recursion(bool byValue)
    {
        var a = new Key(1);
        var b = new Key(2);
        var separate = Lookup(byValue, (Key k) => k.Id);
        bool cycle = true;
        int depth = 0;
        Func<Key, int>? read = null;
        read = Lookup<int>(byValue, k =>
        {
            // Fail safely even if the implementation loses its cycle guard.
            if (++depth > 2) throw new Exception("Undetected recursion");
            try
            {
                if (k == a) return read!(b) + 1;
                if (cycle) return read!(byValue ? a with { } : a);
                return separate(k);
            }
            finally { depth--; }
        });
        Throws<InvalidOperationException>(() => read(a));
        cycle = false;
        Check(read(a) == 3 && read(b) == 2);

        // Equal but distinct keys can be evaluated together under identity.
        if (!byValue)
        {
            IdentityMemo<Key, bool>? other = null;
            other = Memoize.ByIdentity<Key, bool>(k => !ReferenceEquals(k, a) || other!.Get(a with { }));
            Check(other.Get(a));
        }
        else
        {
            ValueMemo<string, int>? folded = null;
            folded = Memoize.ByValue<string, int>(
                k => k == "a" ? folded!.Get("A") : 1, StringComparer.OrdinalIgnoreCase, 2);
            Throws<InvalidOperationException>(() => folded.Get("a"));
        }
    }

    // Force overlapping misses without sleeps. The slower attempt must never overwrite
    // or remove the winner, even if it throws after publication.
    static void ConcurrentMiss(bool byValue)
    {
        var limit = TimeSpan.FromSeconds(10);
        foreach (bool failLate in new[] { false, true })
        {
            using var started = new ManualResetEventSlim();
            using var finish = new ManualResetEventSlim();
            int calls = 0;
            var key = new Key(17);
            var read = Lookup<Result>(byValue, k =>
            {
                if (Interlocked.Increment(ref calls) == 1)
                {
                    started.Set();
                    Check(finish.Wait(limit));
                    if (failLate) throw new IOException();
                }
                return new(k.Id);
            });
            var slow = Task.Run<Result?>(() =>
            {
                if (!failLate) return read(key);
                Throws<IOException>(() => read(key));
                return null;
            });
            Check(started.Wait(limit));
            var winner = read(byValue ? key with { } : key);
            finish.Set();
            Check(slow.Wait(limit));
            Check(failLate || ReferenceEquals(slow.Result, winner));
            Check(winner.Value == key.Id && ReferenceEquals(read(key), winner) && calls == 2);
        }
    }
}
