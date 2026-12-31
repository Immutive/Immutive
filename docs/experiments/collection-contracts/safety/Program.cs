using System.Collections;
using System.Runtime.CompilerServices;
using Immutive.Collections;
using Immutive.SemanticCollections;

static class Program
{
    static int snapshots, probes, intervals, rejections;

    public static void Main()
    {
        Console.WriteLine($".NET {Environment.Version}");
        Boundaries();
        Correction();
        OrderingAndEquality();
        ForeignClaims();
        Console.WriteLine($"PASS {snapshots} snapshots, {probes} cuts, {intervals} intervals, {rejections} rejections");
    }

    static void Require(bool ok, [CallerArgumentExpression(nameof(ok))] string? test = null)
    {
        if (!ok) throw new Exception(test);
    }

    static void Reject(Action action)
    {
        try { action(); }
        catch (ArgumentException) { rejections++; return; }
        throw new Exception("Expected a rejected argument.");
    }

    // The two endpoints are in comparer order. This consumer assumes the source
    // actually honours its declared order and cut positions for the whole call.
    static int CountBetween<T>(ISortedSequence<T> values, T first, T last)
    {
        if (values.OrderingComparer.Compare(first, last) > 0)
            throw new ArgumentException("Endpoints are reversed.");
        return values.UpperBound(last) - values.LowerBound(first);
    }

    static void Inspect(SortedSequence source, double[] expected, bool down)
    {
        ISortedSequence<double> s = source;
        Require(s.Count == expected.Length);
        Require(s.Select(BitConverter.DoubleToInt64Bits)
            .SequenceEqual(expected.Select(BitConverter.DoubleToInt64Bits)));
        var samples = expected.SelectMany(d => new[] { Math.BitDecrement(d), d, Math.BitIncrement(d) })
            .Concat([-double.MaxValue, -1, -0d, +0d, 1, double.MaxValue]).Where(double.IsFinite).ToArray();
        foreach (double low in samples)
        {
            int before = expected.Count(d => down ? d > low : d < low);
            int ties = expected.Count(d => d == low);
            Require(s.LowerBound(low) == before && s.UpperBound(low) == before + ties);
            probes++;
            foreach (double high in samples)
            {
                int cmp = Math.Sign(s.OrderingComparer.Compare(low, high));
                Require(cmp == (down ? -1 : 1) * Math.Sign(low.CompareTo(high)));
                if (low > high) continue;
                int total = expected.Count(d => d >= low && d <= high);
                Require(CountBetween(s, down ? high : low, down ? low : high) == total);
                Require(source.Range(low, high).Count == total);
                intervals++;
            }
        }
        foreach (double bad in new[] { double.NaN, double.PositiveInfinity, double.NegativeInfinity })
        {
            Reject(() => s.LowerBound(bad));
            Reject(() => s.UpperBound(bad));
        }
        snapshots++;
    }

    static void Boundaries()
    {
        foreach (bool down in new[] { false, true })
        {
            // All sorted multisets of 0..6 values from {-1, -0, +0, 1}.
            for (int n = 0; n <= 6; n++)
            for (int negative = 0; negative <= n; negative++)
            for (int zero = 0; zero <= n - negative; zero++)
            for (int negativeZero = 0; negativeZero <= zero; negativeZero++)
            {
                var row = Enumerable.Repeat(-1d, negative).Concat(Enumerable.Repeat(-0d, negativeZero))
                    .Concat(Enumerable.Repeat(+0d, zero - negativeZero))
                    .Concat(Enumerable.Repeat(1d, n - negative - zero)).ToArray();
                if (down) Array.Reverse(row);
                Inspect(StoredSequence.Copy(row, descending: down, allowDuplicates: true), row, down);
            }
        }
        var bids = StoredSequence.Copy([40, 20, 20, 10, 5], descending: true, allowDuplicates: true);
        int wrong = bids.UpperBound(40) - bids.LowerBound(10);
        Require(wrong == -2);
        Reject(() => CountBetween(bids, 10, 40));
        Require(CountBetween(bids, 40, 10) == 4 && bids.Range(10, 40) == (0, 4));
        Console.WriteLine($"Bids: numeric endpoints used directly give {wrong}, comparer order gives 4.");

        // Separately rounding product and sum would give zero instead of -2^-54.
        var thirds = SteppedSequence.Create(-1, 1d / 3, 4);
        var tail = thirds.Slice(2, 2).Slice(1, 1);
        Inspect(tail, [-5.551115123125783e-17], false);
        Require(tail.UpperBound(0) == 1 && tail.LowerBound(0) == 1);
        // Ties-to-even at a magnitude with adjacent representables 2 units apart.
        const double origin = 10_000_000_000_000_000;
        ISteppedSequence sliced = SteppedSequence.Create(origin, 3, 3).Slice(1, 2);
        double regenerated = Math.FusedMultiplyAdd(sliced.Step, 1, sliced[0]);
        Require(sliced[0] == origin + 4 && sliced[1] == origin + 6 && regenerated == origin + 8);
        Console.WriteLine("Regenerating a slice from its rounded head gives +8, indexer gives +6.");
        var max = double.MaxValue;
        Inspect(SteppedSequence.Create(max, -max, 3), [max, 0, -max], true);
        var huge = SteppedSequence.Create(0, 1, int.MaxValue);
        Require(huge.UpperBound(int.MaxValue - 1) == int.MaxValue);
        Require(huge.Slice(1, int.MaxValue - 1).UpperBound(int.MaxValue) == int.MaxValue - 1);
    }

    static void Correction()
    {
        var times = SteppedSequence.Create(0, 0.5, 4);
        Reject(() => times.WithValue(1, 1));
        var fixedTimes = times.WithValue(1, 0.75);
        ISortedSequence<double> correctedView = fixedTimes;
        Require(fixedTimes.GetType() == typeof(StoredSequence) && correctedView is not ISteppedSequence);
        Inspect(times, [0, 0.5, 1, 1.5], false);
        Inspect(fixedTimes, [0, 0.75, 1, 1.5], false);
        Require(CountBetween(times, 0.625, 1) == 1 && CountBetween(fixedTimes, 0.625, 1) == 2);

        var flexible = StoredSequence.Copy(times.ToArray(), allowDuplicates: true);
        var strict = StoredSequence.Copy(times.ToArray());
        Require(flexible.SequenceEqual(strict));
        Reject(() => strict.WithValue(1, 1));
        Inspect(flexible.WithValue(1, 1), [0, 1, 1, 1.5], false);
        Console.WriteLine("Equal contents, different update policies: rejected tie vs accepted tie.");
    }

    sealed record Order(int Id, decimal Amount);

    static void OrderingAndEquality()
    {
        Order[] orders = [new(7, 10m), new(8, 10m), new(9, 12m)];
        var amount = Comparer<Order>.Create((x, y) => x.Amount.CompareTo(y.Amount));
        var byAmount = new External<Order>(orders, amount);
        Require(orders.Distinct().Count() == 3);
        Require(CountBetween(byAmount, orders[0], orders[0]) == 2);
        Require(orders.Count(o => o == orders[0]) == 1);
        Console.WriteLine("Orders: 2 tied by amount, 1 equal by record.");
    }

    static void ForeignClaims()
    {
        double[] raw = [1, 2, 3];
        var forged = new External<double>(raw, Comparer<double>.Default, dropTies: true);
        // Even a plausible in-range cut can be wrong for correctly ordered data.
        Require(CountBetween(forged, 2, 2) == 0);
        Require(CountBetween(StoredSequence.Copy(forged.ToArray()), 2, 2) == 1);

        var borrowed = new External<double>(raw, Comparer<double>.Default);
        var owned = StoredSequence.Copy(raw);
        Require(CountBetween(borrowed, 2, 2) == 1);
        raw[0] = 9;
        Require(raw.Count(x => x == 2) == 1 && CountBetween(borrowed, 2, 2) == 0);
        Reject(() => StoredSequence.Copy(borrowed.ToArray()));
        Require(CountBetween(owned, 2, 2) == 1);

        int direction = 1;
        var unstable = Comparer<int>.Create((a, b) => direction * a.CompareTo(b));
        var switched = new External<int>([1, 2, 3], unstable);
        Require(CountBetween(switched, 2, 2) == 1);
        direction = -1;
        Require(CountBetween(switched, 2, 2) == 0);
        Console.WriteLine("Three wrong counts reproduced: false upper cut, alias mutation, comparer mutation.");
    }

    // Deliberately permits contract violations, including a lying UpperBound.
    sealed class External<T>(T[] items, IComparer<T> order, bool dropTies = false) : ISortedSequence<T>
    {
        public int Count => items.Length;
        public T this[int index] => items[index];
        public IComparer<T> OrderingComparer => order;
        public int LowerBound(T key) => items.TakeWhile(x => order.Compare(x, key) < 0).Count();
        public int UpperBound(T key) => dropTies ? LowerBound(key) :
            items.TakeWhile(x => order.Compare(x, key) <= 0).Count();
        public IEnumerator<T> GetEnumerator() => ((IEnumerable<T>)items).GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
