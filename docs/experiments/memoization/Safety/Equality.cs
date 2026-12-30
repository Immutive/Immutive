global using MemoStudy;

internal static partial class Checks
{
    static Func<K,V> ByValue<K,V>(Func<K,V> f, IEqualityComparer<K>? comparer = null, int capacity = 8)
        where K : notnull => Memoization.ByValue(f, comparer ?? EqualityComparer<K>.Default, capacity).Get;

    sealed class Part(int code, int revision)
    {
        public int Revision { get; } = revision;
        int Code => code;
        public override int GetHashCode() => Code;
        public override bool Equals(object? other) => other is Part p && Code == p.Code;
    }

    sealed class Collision : IEqualityComparer<int>
    {
        public int GetHashCode(int value) => 0;
        public bool Equals(int x, int y) => x == y;
    }

    // A cache hit is incorrect iff two keys the comparer merges have different observations.
    static void Counterexample<K,V>(K a, K b, Func<K,V> observe, IEqualityComparer<K>? comparer = null)
        where K : notnull
    {
        var lookup = ByValue(observe, comparer);
        var equal = EqualityComparer<V>.Default;
        Check((comparer ?? EqualityComparer<K>.Default).Equals(a, b));
        Check(equal.Equals(lookup(a), observe(a)));
        Check(!equal.Equals(lookup(b), observe(b)));
    }

    static void Equality()
    {
        Counterexample(new Part(7, 1), new Part(7, 2), k => k.Revision);
        Counterexample(0d, -0d, BitConverter.DoubleToInt64Bits);
        Counterexample(BitConverter.Int64BitsToDouble(0x7ff8000000000001L),
            BitConverter.Int64BitsToDouble(0x7ff8000000000002L), BitConverter.DoubleToInt64Bits);
        Counterexample(1.0m, 1.00m, v => decimal.GetBits(v)[3]);
        Counterexample("a", "A", k => k[0], StringComparer.OrdinalIgnoreCase);
        var sets = HashSet<int>.CreateSetComparer();
        Counterexample<HashSet<int>,int>([2, 1], [1, 2], s => s.First(), sets);

        var a = new Key(1);
        var b = new Key(1);
        bool Same(Key k) => ReferenceEquals(k, a);
        Counterexample(a, b, Same);
        var identity = Memoization.ByIdentity<Key, bool>(Same);
        Check(identity.Get(a) && !identity.Get(b) && identity.Get(a));
        Throws<ArgumentNullException>(() => identity.Get(null!));
        Throws<ArgumentNullException>(() => Memoization.ByIdentity<Key,int>(null!));
        Throws<ArgumentNullException>(() => Memoization.ByValue<Key,int>(k => k.Id, null!, 2));
        Throws<ArgumentOutOfRangeException>(() => ByValue<int,int>(n => n, capacity: 0));
        foreach (var byValue in new[] { false, true })
        {
            int calls = 0;
            string? Null(Key k) { calls++; return null; }
            Func<Key,string?> memo = byValue ? ByValue<Key,string?>(Null)
                : Memoization.ByIdentity<Key,string?>(Null).Get;
            Check(memo(a) is null && memo(a) is null && calls == 1);
            Check(memo(b) is null && calls == (byValue ? 1 : 2));
        }

        int count = 0;
        var fifo = ByValue<int,int>(x => { count++; return x * x; }, new Collision(), 2);
        foreach (int i in new[] { 1, 2, 1, 3, 2, 1 })
            Check(fifo(i) == i * i);
        Check(count == 4);

        // A coarse comparer can also hide an exception on a distinct input.
        static double Reciprocal(double n) =>
            double.IsNegative(n) ? throw new ArithmeticException() : 1 / n;
        var coarse = ByValue<double,double>(Reciprocal);
        Check(double.IsPositiveInfinity(coarse(0)));
        Throws<ArithmeticException>(() => Reciprocal(-0d));
        Check(double.IsPositiveInfinity(coarse(-0d)));

        Console.WriteLine("Detected invalid equality for custom Equals, sign/NaN bits, scale, case, " +
            "iteration order, reference identity, exception. Identity, null, guards, collisions and FIFO passed.");
    }
}
