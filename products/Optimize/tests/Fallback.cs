using System.Collections.Immutable;
using System.Globalization;
using System.Linq.Expressions;
using Immutive.Optimize;

static partial class Program
{
    private static int calls;

    private readonly record struct Charge(decimal Price)
    {
        public int Units => ++calls;
    }

    private readonly record struct MutableRead(int Units)
    {
        public int Value { get => field + ++calls; init; }
    }

    private sealed record Parcel(int Units);
    private readonly record struct Conversion(int Number)
    {
        public static implicit operator int(Conversion value) => ++calls;
    }

    static int Read(ImmutableList<Charge> x) => x.Sum(c => c.Units);
    static decimal Bill(ImmutableList<Charge> x) => x.Sum(c => c.Price);
    static int Local(ImmutableList<int> x, int rate) => x.Sum(n => n * rate);
    static int Wrap(ImmutableList<int> x) => x.Sum(n => Callback(n));

    static int Callback(int n)
    {
        calls++;
        if (calls == 2) throw new OperationCanceledException();
        return n;
    }

    static void Fallback()
    {
        var initial = Optimization.Current;
        var prices = ImmutableList.CreateRange(Enumerable.Repeat(new Charge(0m), 256));
        int[] original = decimal.GetBits(Bill(prices));
        var changed = prices.SetItem(0, new Charge(120.00m));
        var other = prices.SetItem(0, new Charge(120m));
        Equal(false, decimal.GetBits(Bill(changed)).SequenceEqual(decimal.GetBits(Bill(other))));
        Equal(true, original.SequenceEqual(decimal.GetBits(Bill(prices))));
        var signed = prices.SetItem(0, new Charge(new decimal(0, 0, 0, true, 2)));
        Equal(true, decimal.GetBits(signed.AsEnumerable().Sum(c => c.Price)).SequenceEqual(decimal.GetBits(Bill(signed))));
        Equal(32896, Read(prices));
        Equal(98432, Read(prices));
        Equal(512, calls);

        var numbers = Enumerable.Range(0, 256).ToImmutableList();
        Equal(32640, Local(numbers, 1));
        Equal(65280, Local(numbers, 2));
        calls = 0;
        Throws<OperationCanceledException>(() => Wrap(numbers));
        Equal(2, calls);
        Equal(32640, Wrap(numbers));
        Equal(258, calls);
        calls = 0;
        Equal(true, numbers.Any(n => ++calls == 2));
        Equal(2, calls);
        var records = numbers.Select(n => new MutableRead(n)).ToImmutableList();
        _ = records.Sum(x => x.Value);
        Equal(258, calls);
        var conversions = numbers.Select(n => new Conversion(n)).ToImmutableList();
        _ = conversions.Sum(x => (int)x);
        Equal(514, calls);

        var parcels = numbers.Select(n => new Parcel(n)).ToImmutableList();
        var fresh = parcels.Select(p => new Parcel(p.Units)).ToArray();
        var next = parcels.Select(p => new Parcel(p.Units)).ToArray();
        Equal(false, ReferenceEquals(fresh, next));
        Equal(false, ReferenceEquals(fresh[0], next[0]));
        fresh[0] = new(55);
        Equal(0, next[0].Units);
        Throws<NullReferenceException>(() => parcels.Add(null!).Sum(p => p.Units));
        var fractions = ImmutableList.Create(1e16, 1d, -1e16);
        Equal(0d, fractions.Sum());
        Equal(1d, fractions.SetItem(1, -1e16).SetItem(2, 1).Sum());
        var old = CultureInfo.CurrentCulture;
        try
        {
            var amounts = ImmutableList.CreateRange(Enumerable.Repeat("1,234", 128));
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
            Equal(128 * 1234m, amounts.Sum(s => decimal.Parse(s)));
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            Equal(128 * 1.234m, amounts.Sum(s => decimal.Parse(s)));
        }
        finally { CultureInfo.CurrentCulture = old; }
        Expression<Func<ImmutableList<int>, int>> tree = xs => xs.Sum(x => x);
        Equal(typeof(Enumerable), ((MethodCallExpression)tree.Body).Method.DeclaringType);
        Equal(32640, Excluded.Sum(numbers));
        Equal(initial, Optimization.Current);
    }
}
