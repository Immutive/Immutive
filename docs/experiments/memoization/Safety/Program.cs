using System.Runtime.CompilerServices;

internal static partial class Checks
{
    public static void Main(string[] args)
    {
        switch (args)
        {
            case ["cycle"]: LazyCycle(); return;
            case ["heap"]: Heap(); return;
            case []: break;
            default: throw new ArgumentException("Use no arguments, cycle, or heap.");
        }

        Console.WriteLine($".NET {Environment.Version}");
        Equality();
        Assumptions();
        HiddenInputs();
        Contention();
        EvictionRace();
        Lifetimes();
    }

    static void Check(bool ok, [CallerArgumentExpression(nameof(ok))] string expression = "")
    {
        if (!ok) throw new InvalidOperationException(expression);
    }

    static void Throws<E>(Action act) where E : Exception
    {
        try { act(); }
        catch (E) { return; }
        throw new InvalidOperationException($"Expected {typeof(E).Name}");
    }

    sealed record Key(int Id);
    sealed record Answer(int Value);

    // Negative control. A mutable field participates in record copy, equality and hashing.
    sealed record Cached(int Units)
    {
        int? amount;
        public int Amount => amount ??= Units * 2;
    }

    sealed record Shallow(int[] Units);

    static void Assumptions()
    {
        var key = new Key(2);
        var row = new Shallow([2]);
        var first = Memoization.ByIdentity<Shallow, int>(r => r.Units[0]);
        Check(first.Get(row) == 2);
        var copy = row with { };
        copy.Units[0] = 3;
        Check(first.Get(row) != row.Units[0]);

        var cached = new Cached(2);
        int hash = cached.GetHashCode();
        Check(cached == new Cached(2) && cached.Amount == 4);
        Check(cached != new Cached(2) && cached.GetHashCode() != hash);
        var edited = cached with { Units = 3 };
        Check(edited.Amount != edited.Units * 2);
        Check(System.Text.Json.JsonSerializer.Serialize(edited).Contains("\"Amount\":4"));
        var external = Memoization.ByIdentity<Key, int>(k => k.Id * 2);
        Check(external.Get(key) == 4 && external.Get(key with { Id = 3 }) == 6);

        var mutable = Memoization.ByIdentity<Key, int[]>(k => [k.Id]);
        mutable.Get(key)[0]++;
        Check(mutable.Get(key)[0] != key.Id);

        int rate = 2;
        int Total(Key k) => k.Id * rate;
        var hidden = Memoization.ByIdentity<Key, int>(Total);
        Check(hidden.Get(key) == Total(key));
        rate = 3;
        Check(hidden.Get(key) != Total(key));
        static Func<Key,int> ForRate(int fixedRate)
            => Memoization.ByIdentity<Key, int>(k => k.Id * fixedRate).Get;
        var oldPrice = ForRate(2);
        var newPrice = ForRate(3);
        Check(oldPrice(key) == 4 && newPrice(key) == 6 && oldPrice(key) == 4);

        // The same child appears at two positions in different branches.
        var byChild = Memoization.ByIdentity<Key, int>(k => k.Id * 1);
        Check(byChild.Get(key) == 2 && byChild.Get(key) != key.Id * 2);
        var withPosition = ByValue<(Key Child,int Position),int>(p => p.Child.Id * p.Position);
        Check(withPosition((key, 1)) == 2 && withPosition((key, 2)) == 4);

        Check(1e20 + (-1e20 + 1d) != (1e20 + -1e20) + 1d);
        int top = int.MaxValue;
        Throws<OverflowException>(() => _ = checked((top + 1) - 1));
        Check(checked(top + (1 - 1)) == top);

        var deferred = Memoization.ByIdentity<Key, IEnumerable<int>>(k => new[] { k }.Select(Total));
        var sequence = deferred.Get(key);
        int observed = sequence.Single();
        rate++;
        Check(deferred.Get(key).Single() != observed);
        var resource = Memoization.ByIdentity<Key, MemoryStream>(_ => new());
        resource.Get(key).Dispose();
        Throws<ObjectDisposedException>(() => resource.Get(key).WriteByte(1));
        var failedTask = Memoization.ByIdentity<Key, Task<int>>(_ => Task.FromException<int>(new IOException()));
        var fault = failedTask.Get(key);
        Throws<IOException>(() => fault.GetAwaiter().GetResult());
        Check(ReferenceEquals(fault, failedTask.Get(key)));
        Console.WriteLine("Detected shallow copy, stale record/JSON, mutable result, external state, " +
            "position, regrouping, deferred/disposed/faulted results. Snapshot and full-key controls passed.");
    }

    sealed class TestClock : TimeProvider
    {
        public int Day { get; set; } = 1;
        public override DateTimeOffset GetUtcNow() => new(2026, 1, Day, 0, 0, 0, TimeSpan.Zero);
    }

    static void HiddenInputs()
    {
        var key = new Key(-1);
        var clock = new TestClock();
        var today = Memoization.ByIdentity<Key,int>(_ => clock.GetUtcNow().Day);
        Check(today.Get(key) == clock.GetUtcNow().Day);
        clock.Day++;
        Check(today.Get(key) != clock.GetUtcNow().Day);

        var rng = new Random(42);
        var random = Memoization.ByIdentity<Key,int>(_ => rng.Next());
        int saved = random.Get(key);
        Check(random.Get(key) == saved && saved != rng.Next());

        var before = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            var local = (System.Globalization.CultureInfo)before.Clone();
            local.NumberFormat.NegativeSign = "first";
            System.Globalization.CultureInfo.CurrentCulture = local;
            var format = Memoization.ByIdentity<Key,string>(k => k.Id.ToString());
            Check(format.Get(key) == "first1");
            local.NumberFormat.NegativeSign = "second";
            Check(format.Get(key) != key.Id.ToString());
        }
        finally { System.Globalization.CultureInfo.CurrentCulture = before; }
        Console.WriteLine("Detected stale clock, RNG and current culture observations.");
    }

    // Each Lazy factory already holds its own monitor before reading the other value.
    // Use a separate invocation so the two background threads never affect heap tests.
    static void LazyCycle()
    {
        using var ready = new Barrier(2);
        using var entered = new CountdownEvent(2);
        var values = new Lazy<int>[2];
        Thread Start(int i)
        {
            values[i] = new(() =>
            {
                Check(ready.SignalAndWait(TimeSpan.FromSeconds(5)));
                entered.Signal();
                return values[1 - i].Value;
            });
            var thread = new Thread(() => _ = values[i].Value) { IsBackground = true };
            thread.Start();
            return thread;
        }

        var left = Start(0);
        var right = Start(1);
        Check(entered.Wait(TimeSpan.FromSeconds(6)));
        Check(!left.Join(200) && !right.Join(200));
        Console.WriteLine($"Observed Lazy A->B and B->A blocked after both entered (.NET {Environment.Version})");
    }
}
