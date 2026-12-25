using System.Runtime.CompilerServices;
using Samples;

namespace GenericProbe;

internal static class Checks
{
    internal static void Require(bool test, [CallerArgumentExpression(nameof(test))] string? why = null)
    {
        if (!test) throw new InvalidOperationException(why);
    }

    private static void Reject<T>(Action call) where T : Exception
    {
        try { call(); }
        catch (T) { return; }
        throw new InvalidOperationException($"Expected {typeof(T).Name}");
    }

    private sealed record Quote(string Label, Price Price);
    private sealed record Region(string Name);
    private sealed record Number(double Value, decimal Cost);
    private sealed class Mutable { public int State; }
    private sealed class Collision : IEqualityComparer<Region>
    {
        public int GetHashCode(Region x) => 0;
        public bool Equals(Region? x, Region? y) => x == y;
    }

    internal static void Run()
    {
        var c = new InterningContext();
        Reject<ArgumentNullException>(() => c.Intern<string>(null!));
        Reject<ArgumentException>(() => c.Intern<object>("text"));
        var a = c.Intern(new Region("West"));
        Require(ReferenceEquals(a, c.Intern(new Region("West"))));
        Require(!ReferenceEquals(a, new InterningContext().Intern(new Region("West"))));
        Reject<InvalidOperationException>(() => c.Intern(a, new Collision()));
        var s = c.Intern(new string('A', 3));
        Require(ReferenceEquals(s, c.Intern(new string('A', 3))));
        var collisions = new Collision();
        var parallel = new InterningContext();
        var output = new Region[4096];
        Parallel.For(0, output.Length, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i =>
            output[i] = parallel.Intern(new Region((i % 16).ToString()), collisions));
        for (int i = 0; i < output.Length; i++)
        {
            Require(output[i].Name == (i % 16).ToString());
            Require(ReferenceEquals(output[i], output[i % 16]));
        }
        bool reenter = true;
        var recovery = new InterningContext();
        var callback = EqualityComparer<Region>.Create((x, y) => x == y, x =>
        {
            if (reenter) recovery.Intern("nested");
            return 0;
        });
        Reject<InvalidOperationException>(() => recovery.Intern(new Region("X"), callback));
        reenter = false;
        var saved = recovery.Intern(new Region("X"), callback);
        Require(ReferenceEquals(saved, recovery.Intern(new Region("X"), callback)));
        Counterexamples();
        foreach (var format in Enum.GetValues<Format>()) CheckFormat(format);
        var (used, keep) = MixedFormats();
        var weak = Released();
        Collect();
        Require(!weak.IsAlive && !used.IsAlive);
        GC.KeepAlive(keep);
        Console.WriteLine("PASS scope, type, collision, parallel, ownership, negative equality controls, 3 wire formats and projections");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (WeakReference Context, Item[] Output) MixedFormats()
    {
        // No serializer owns the context. Retaining the result must not keep the pool alive.
        var context = new InterningContext();
        var output = new List<Item>();
        foreach (var format in Enum.GetValues<Format>())
        {
            var r = Wire.Decode(format, Wire.Known(format)).Single();
            var price = context.Intern(Price.Create(r.Code, new decimal(r.Units, 0, 0, false, (byte)r.Scale),
                BitConverter.Int64BitsToDouble(r.Bits)), Exact.Prices);
            var item = context.Intern(Item.Create(r.Label, price), Exact.Parents);
            output.Add(item);
            Require(ReferenceEquals(output[0], item));
        }
        return (new(context), output.ToArray());
    }

    private static void Counterexamples()
    {
        // Deliberate failures of substitutability. Never use these as successful benchmarks.
        var pool = new InterningContext();
        // Interning a parent never rewrites its children.
        var x = pool.Intern(new Listing("a", new Rate("USD", 1, 0, 0)));
        var y = pool.Intern(new Listing("b", new Rate("USD", 1, 0, 0)));
        Require(x.Rate == y.Rate && !ReferenceEquals(x.Rate, y.Rate));
        var usd = pool.Intern(Price.Create("USD", 1m, 0));
        Require(pool.Intern(Price.Create("USD", 2m, 0)).Amount == 1m);
        Require(!ReferenceEquals(pool.Intern(Item.Create("A", usd)), pool.Intern(Item.Create("A", usd))));
        var quote = pool.Intern(new Quote("label", usd));
        var wrong = pool.Intern(new Quote("label", Price.Create("USD", 2m, 0)));
        Require(ReferenceEquals(quote, wrong) && wrong.Price.Amount == 1m);
        var text = new InterningContext();
        text.Intern("USD", StringComparer.OrdinalIgnoreCase);
        Require(text.Intern("usd", StringComparer.OrdinalIgnoreCase) == "USD");
        var n = pool.Intern(new Number(0d, 1.0m));
        Require(ReferenceEquals(n, pool.Intern(new Number(-0d, 1.00m))));
        var nan = pool.Intern(new Number(BitConverter.Int64BitsToDouble(0x7ff8000000000001), 0m));
        Require(ReferenceEquals(nan, pool.Intern(new Number(BitConverter.Int64BitsToDouble(0x7ff8000000000002), 0m))));
        var m = new Mutable();
        pool.Intern(m).State = 3;
        Require(m.State == 3);
        var first = new Mutable();
        var byAll = EqualityComparer<Mutable>.Create((_, _) => true, _ => 0);
        var unsafePool = new InterningContext();
        unsafePool.Intern(first, byAll);
        unsafePool.Intern(new Mutable(), byAll).State = 4;
        Require(first.State == 4);
    }

    private static void CheckFormat(Format format)
    {
        Blobs.Check(format);
        foreach (var m in new[] { Mode.ChildGeneric, Mode.ChildSet })
        {
            Row[] repeats = [new("A","USD",10,1,0), new("A","USD",10,1,0)];
            var two = new Projection(m).Read(format, Wire.Encode(format, repeats));
            Require(!ReferenceEquals(two[0], two[1]) && ReferenceEquals(two[0].Cost, two[1].Cost));
        }
        foreach (int first in new[] { 1, 2 })
        {
            Row[] pair = [new("x","USD",first,0,0), new("x","USD",3 - first,0,0)];
            var bytes = Wire.Encode(format, pair);
            var pool = new InterningContext();
            var wrong = Wire.Decode(format, bytes).Select(r => pool.Intern(Price.Create(r.Code, r.Units, 0))).ToArray();
            Require(wrong[0].Amount == first && wrong[1].Amount == first && wrong[1].Amount != pair[1].Units);
            Verify(pair, new Projection(Mode.Generic).Read(format, bytes), Mode.Generic);
        }
        Row[] input = [new("A","USD",10,1,0), new("A","USD",10,1,0), new("B","USD",10,1,0),
            new("A","USD",100,2,0), new("A","USD",10,1,long.MinValue), new("A","USD",20,1,0),
            new(null,"USD",10,1,0), new("","USD",10,1,0), new("東京","JPY",200,0,0)];
        foreach (var rows in new[] { input, input.Reverse().ToArray() })
        {
            var bytes = Wire.Encode(format, rows);
            var decoded = Wire.Decode(format, bytes);
            Require(decoded.Length == rows.Length);
            for (int i = 0; i < rows.Length; i++) Require(rows[i].Fields == decoded[i].Fields);
            foreach (var mode in Enum.GetValues<Mode>().Where(m => m is not (Mode.Bcl or Mode.Adaptive or Mode.ChildGeneric or Mode.ChildSet)))
            {
                if (mode is not (Mode.StrictPost or Mode.StrictPre))
                {
                    var recordMap = new Records(mode);
                    var listings = recordMap.Map(decoded);
                    for (int i = 0; i < rows.Length; i++)
                    {
                        var entry = listings[i];
                        var rate = entry.Rate;
                        Require((entry.Label, rate.Code, rate.Units, rate.Scale, rate.Bits) == rows[i].Fields);
                        for (int j = 0; j < i; j++)
                        {
                            Require(ReferenceEquals(entry, listings[j]) == (mode != Mode.None && rows[i].Fields == rows[j].Fields));
                            Require(ReferenceEquals(rate, listings[j].Rate) == (mode != Mode.None &&
                                (rows[i].Code, rows[i].Units, rows[i].Scale, rows[i].Bits) ==
                                (rows[j].Code, rows[j].Units, rows[j].Scale, rows[j].Bits)));
                        }
                    }
                }
                var map = new Projection(mode);
                var values = map.Read(format, bytes);
                Verify(rows, values, mode);
                var again = map.Read(format, bytes);
                Require(ReferenceEquals(values[0], again[0]) == (mode != Mode.None));
                Require(!ReferenceEquals(values[0], new Projection(mode).Read(format, bytes)[0]));
                Reject<ArgumentException>(() => map.Read(format, Wire.Encode(format, [new("A","USD",-1,0,0)])));
                Reject<ArgumentException>(() => map.Read(format, Wire.Encode(format, [new("A","USD",10,1,0x7ff0000000000000)])));
                Reject<ArgumentException>(() => map.Read(format, Wire.Encode(format, [new(new string('x',65),"USD",10,1,0)])));
                Reject<ArgumentOutOfRangeException>(() => map.Read(format, Wire.Encode(format, [
                    new("valid","USD",1,1,0), new("bad scale","USD",1,29,0), new("bad code"," ",1,1,0)])));
                Reject<ArgumentException>(() => map.Read(format, Wire.Encode(format, [new("A"," ",0,0,0)])));
                var normalized = map.Read(format, Wire.Encode(format, [new("A"," USD ",10,1,0)]));
                Require(normalized.Single().Cost.Code == "USD");
                Verify(rows, map.Read(format, bytes), mode);
            }
        }
        Require(Wire.Decode(format, Wire.Encode(format, [])).Length == 0);
        Require(Wire.Decode(format, Wire.Known(format)).Single().Fields == ("A","USD",10,1,0L));
        Reject<InvalidDataException>(() => Wire.Decode(format, [0xff, 0xff, 0xff]));
    }

    // Independent observations, never the pooled model's Equals or its comparers.
    internal static void Verify(Row[] expected, Item[] actual, Mode mode)
    {
        Require(actual.Length == expected.Length);
        var items = new Dictionary<(string?,string,int,int,long),Item>();
        var prices = new Dictionary<(string,int,int,long),Price>();
        var distinct = new HashSet<object>(ReferenceEqualityComparer.Instance);
        for (int i = 0; i < expected.Length; i++)
        {
            var row = expected[i];
            var item = actual[i];
            var p = item.Cost;
            Require(item.Label == row.Label && p.Code == row.Code &&
                    BitConverter.DoubleToInt64Bits(p.Bias) == row.Bits);
            var bits = decimal.GetBits(p.Amount);
            Require(bits[0] == row.Units && bits[1] == 0 && bits[2] == 0 && bits[3] == row.Scale << 16);
            if (mode == Mode.None) Require(distinct.Add(item) && distinct.Add(p));
            else
            {
                if (!items.TryAdd(row.Fields, item)) Require(ReferenceEquals(items[row.Fields], item));
                var key = (row.Code,row.Units,row.Scale,row.Bits);
                if (!prices.TryAdd(key,p)) Require(ReferenceEquals(prices[key],p));
            }
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference Released()
    {
        var c = new InterningContext();
        return new WeakReference(c.Intern(new Region("temporary")));
    }

    internal static void Collect()
    {
        GC.Collect(2, GCCollectionMode.Forced, true, true);
        GC.WaitForPendingFinalizers();
        GC.Collect(2, GCCollectionMode.Forced, true, true);
    }
}
