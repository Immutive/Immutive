using System.Runtime.CompilerServices;
using Immutive.Memoization;

static partial class Program
{
    sealed record Key(int Id);
    sealed record Result(int Value);

    static void Main()
    {
        Arguments();
        FunctionIsolation();
        Equivalence();
        CallerResponsibilities();
        foreach (bool byValue in new[] { false, true })
        {
            NullResults(byValue);
            Retry(byValue);
            Recursion(byValue);
            ConcurrentMiss(byValue);
        }
        Lifetime();
        Console.WriteLine($"PASS .NET {Environment.Version} identity, value, safety, recovery, contention, GC");
    }

    static void Check(bool ok, [CallerArgumentExpression(nameof(ok))] string expression = "")
    {
        if (!ok) throw new Exception(expression);
    }

    static E Throws<E>(Action action) where E : Exception
    {
        try { action(); }
        catch (E error) { return error; }
        throw new Exception($"Expected {typeof(E).Name}");
    }

    static Func<Key, T> Lookup<T>(bool byValue, Func<Key, T> compute) => byValue
        ? Memoize.ByValue(compute, EqualityComparer<Key>.Default, 2).Get
        : Memoize.ByIdentity(compute).Get;

    static void Arguments()
    {
        var comparer = EqualityComparer<int>.Default;
        Throws<ArgumentNullException>(() => Memoize.ByIdentity<Key, int>(null!));
        Throws<ArgumentNullException>(() => Memoize.ByValue<int, int>(null!, comparer, 1));
        Throws<ArgumentNullException>(() => Memoize.ByValue<int, int>(n => n, null!, 1));
        foreach (int capacity in new[] { -1, 0 })
            Throws<ArgumentOutOfRangeException>(() => Memoize.ByValue<int, int>(n => n, comparer, capacity));
        foreach (bool byValue in new[] { false, true })
        {
            var lookup = Lookup<int>(byValue, _ => throw new Exception("Computed for a null key"));
            Throws<ArgumentNullException>(() => lookup(null!));
        }
    }

    static void FunctionIsolation()
    {
        var key = new Key(7);
        // A table accepts a different factory on each lookup, but ignores it on a hit.
        var table = new ConditionalWeakTable<Key, Result>();
        Check(table.GetValue(key, k => new(k.Id)).Value == 7);
        Check(table.GetValue(key, k => new(2 * k.Id)).Value == 7);

        foreach (bool byValue in new[] { false, true })
        {
            var single = Lookup<Result>(byValue, k => new(k.Id));
            var twice = Lookup<Result>(byValue, k => new(2 * k.Id));
            Check(single(key).Value == 7 && twice(key).Value == 14 && single(key).Value == 7);
        }
    }

    static void NullResults(bool byValue)
    {
        int calls = 0;
        var read = Lookup<string?>(byValue, _ => { calls++; return null; });
        var key = new Key(5);
        Check(read(key) is null && read(key) is null && calls == 1);
        Check(read(key with { }) is null && calls == (byValue ? 1 : 2));
    }

    sealed class IdentityOnly
    {
        public override int GetHashCode() => throw new Exception("Unexpected hash");
        public override bool Equals(object? other) => throw new Exception("Unexpected comparison");
    }

    sealed class Collision : IEqualityComparer<int>
    {
        public int GetHashCode(int value) => 0;
        public bool Equals(int x, int y) => x == y;
    }

    static void Equivalence()
    {
        var key = new IdentityOnly();
        var identity = Memoize.ByIdentity<IdentityOnly, bool>(k => ReferenceEquals(key, k));
        Check(identity.Get(key) && !identity.Get(new()) && identity.Get(key));

        int calls = 0;
        var fifo = Memoize.ByValue<int, int>(i => { calls++; return i * i; }, new Collision(), 2);
        foreach (var (input, expectedCalls) in new[] { (1, 1), (2, 2), (1, 2), (3, 3), (2, 3), (1, 4) })
            Check(fifo.Get(input) == input * input && calls == expectedCalls);

        var folded = Memoize.ByValue<string, Result>(s => new(s.Length), StringComparer.OrdinalIgnoreCase, 1);
        Check(ReferenceEquals(folded.Get("a"), folded.Get("A")));
        var first = folded.Get("a");
        Check(folded.Get("bb").Value == 2 && !ReferenceEquals(first, folded.Get("a")));
    }

    // Deliberately violate one precondition, then check the corrected usage.
    static void CallerResponsibilities()
    {
        var coarse = Memoize.ByValue<double, long>(
            BitConverter.DoubleToInt64Bits, EqualityComparer<double>.Default, 2);
        Check(coarse.Get(0d) == BitConverter.DoubleToInt64Bits(0d));
        Check(coarse.Get(-0d) != BitConverter.DoubleToInt64Bits(-0d));
        var exact = Memoize.ByValue<long, long>(bits => bits, EqualityComparer<long>.Default, 2);
        foreach (var n in new[] { 0d, -0d })
            Check(exact.Get(BitConverter.DoubleToInt64Bits(n)) == BitConverter.DoubleToInt64Bits(n));

        var row = new Row([2]);
        var read = Memoize.ByIdentity<Row, int>(r => r.Items[0]);
        Check(read.Get(row) == 2);
        var copy = row with { };
        copy.Items[0]++;
        Check(read.Get(row) != row.Items[0]);
        var snapshot = new Key(row.Items[0]);
        var fromSnapshot = Memoize.ByIdentity<Key, int>(k => k.Id);
        row.Items[0]++;
        var replacement = snapshot with { Id = row.Items[0] };
        Check(fromSnapshot.Get(snapshot) == 3 && fromSnapshot.Get(replacement) == 4);

        var key = new Key(3);
        var outputs = Memoize.ByIdentity<Key, int[]>(k => [k.Id]);
        outputs.Get(key)[0]++;
        Check(outputs.Get(key)[0] != key.Id);
        var safe = Memoize.ByIdentity<Key, Result>(k => new(k.Id));
        var edited = safe.Get(key) with { Value = 4 };
        Check(edited.Value == 4 && safe.Get(key).Value == key.Id);

        int rate = 2;
        var hidden = Memoize.ByIdentity<Key, int>(k => k.Id * rate);
        Check(hidden.Get(key) == key.Id * rate);
        rate++;
        Check(hidden.Get(key) != key.Id * rate);
        static IdentityMemo<Key, int> Price(int factor) => Memoize.ByIdentity<Key, int>(k => k.Id * factor);
        var old = Price(2);
        var current = Price(3);
        Check(old.Get(key) == 6 && current.Get(key) == 9 && old.Get(key) == 6);
    }

    sealed record Row(int[] Items);
}
