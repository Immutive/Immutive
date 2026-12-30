using System.Collections.Immutable;
using System.Numerics;
using System.Runtime.CompilerServices;
using Immutive.ValueCollections;

if (args is ["--bench"])
{
    Benchmark.Run();
    return;
}
if (args.Length != 0) throw new ArgumentException("Use no arguments for checks or --bench for timings.");

Check.All<int>(rows => rows.Sum());
Check.All<long>(rows => rows.Sum());
Check.History(ImmutableList.Create(2L, 5, 7));
Check.History(new ValueList<long>([2, 5, 7]));
Check.Boundaries();
Console.WriteLine("PASS");

static class Check
{
    static void Require(bool ok, [CallerArgumentExpression(nameof(ok))] string? expression = null)
    {
        if (!ok) throw new Exception(expression);
    }

    // The independent result is always Enumerable.Sum on a concrete tree, never the probe's fold.
    public static void All<T>(Func<IImmutableList<T>, T> original)
        where T : unmanaged, IBinaryInteger<T>, IMinMaxValue<T>
    {
        T[] alphabet = [T.MinValue, -T.One, T.Zero, T.One, T.MaxValue];
        int[] hit = new int[3], miss = new int[3];
        int observed = 0, failure = 0, hidden = 0, falseAny = 0;
        for (int length = 0, size = 1; length <= 4; length++, size *= alphabet.Length)
        for (int code = 0; code < size; code++)
        {
            var builder = ImmutableList.CreateBuilder<T>();
            for (int i = 0, seed = code; i < length; i++, seed /= alphabet.Length)
                builder.Add(alphabet[seed % alphabet.Length]);
            var rows = builder.ToImmutable();
            T sum;
            try { sum = original(rows); }
            catch (OverflowException) { continue; } // No successful predecessor available.
            var books = Enum.GetValues<Proof>().Select(p => Bounds<T>.Read(rows, p)).ToArray();
            foreach (var book in books) Require(book.Sum == sum);

            // For Any(positive), an exact positive subtotal suffices even when Total <= 0.
            bool any = rows.Any(v => v > T.Zero);
            Require((books[(int)Proof.Both].Positive > 0) == any);
            if (any != (sum > T.Zero)) falseAny++;

            void Compare(ImmutableList<T> next, T oldValue, T newValue)
            {
                observed++;
                T expected = default;
                bool overflow = false;
                try { expected = original(next); }
                catch (OverflowException)
                {
                    overflow = true;
                    failure++;
                    var final = Int128.CreateChecked(sum) - Int128.CreateChecked(oldValue) + Int128.CreateChecked(newValue);
                    if (final >= Int128.CreateChecked(T.MinValue) && final <= Int128.CreateChecked(T.MaxValue))
                        hidden++;
                }
                foreach (var policy in Enum.GetValues<Proof>())
                {
                    var i = (int)policy;
                    if (books[i].TryChange(oldValue, newValue, policy, out var after))
                    {
                        hit[i]++;
                        Require(!overflow && after.Sum == expected);
                        if (policy != Proof.Prefix) Require((after.Positive > 0) == next.Any(v => v > T.Zero));
                    }
                    else
                    {
                        if (!overflow) miss[i]++;
                        try
                        {
                            var scan = Bounds<T>.Read(next, policy);
                            Require(!overflow && scan.Sum == expected);
                        }
                        catch (OverflowException) { Require(overflow); }
                    }
                }
            }

            for (int i = 0; i <= length; i++)
            {
                foreach (var value in alphabet)
                {
                    Compare(rows.Insert(i, value), T.Zero, value);
                    if (i < length) Compare(rows.SetItem(i, value), rows[i], value);
                }
                if (i < length) Compare(rows.RemoveAt(i), rows[i], T.Zero);
            }
        }
        Console.WriteLine($"{typeof(T).Name} checked={observed} overflow={failure} final-only-wrong={hidden} any-vs-total={falseAny}");
        foreach (var policy in Enum.GetValues<Proof>())
        {
            int i = (int)policy;
            Require(hit[i] + miss[i] + failure == observed);
            Console.WriteLine($"  {policy} delta={hit[i]} safe-rescan={miss[i]}");
        }
        Require(hidden > 0 && falseAny > 0 && hit[2] > hit[0] && hit[2] > hit[1]);
    }

    public static void History(IImmutableList<long> a)
    {
        foreach (var proof in Enum.GetValues<Proof>())
        {
            var cursor = new Cursor<long>(proof);
            Require(cursor.Observe(a) == 14);
            var direct = cursor.Edit(a, Kind.Set, 0, -1, out long result);
            Require(result == 11 && cursor.Route == Route.Delta);

            var b = a.SetItem(2, 100);
            Require(cursor.Observe(b) == 107);
            // Two edits became visible after a held edit. A different session was also observed.
            var held = direct.SetItem(1, 20);
            var accepted = cursor.Edit(held, Kind.Set, 0, 1, out result);
            Require(result == 28 && cursor.Route == Route.Unknown);
            var other = cursor.Edit(a, Kind.Insert, 3, 1, out result);
            Require(result == 15 && cursor.Route == Route.Unknown);
            var branch = cursor.Edit(other, Kind.Delete, 0, 0, out result);
            Require(result == 13 && cursor.Route == Route.Delta);
            Require(cursor.Observe(accepted) == 28 && cursor.Observe(branch) == 13);

            var random = new Random(462);
            var head = a;
            for (int i = 0; i < 2000; i++)
            {
                var op = head.Count == 0 ? Kind.Insert : (Kind)random.Next(3);
                int index = random.Next(op == Kind.Insert ? head.Count + 1 : head.Count);
                long item = random.Next(-32, 33);
                head = cursor.Edit(head, op, index, item, out result);
                Require(result == head.Sum());
            }

            // Even when the final mathematical total fits, the second checked addition fails.
            var near = a.SetItem(0, long.MaxValue).SetItem(1, 0).SetItem(2, -1);
            Require(cursor.Observe(near) == long.MaxValue - 1);
            try { cursor.Edit(near, Kind.Set, 1, 1, out _); throw new Exception("missed overflow"); }
            catch (OverflowException) { }
            try { cursor.Edit(near, Kind.Set, 7, 0, out _); throw new Exception("missed bad index"); }
            catch (ArgumentOutOfRangeException) { }
            Require(cursor.Observe(near) == long.MaxValue - 1 && cursor.Route == Route.Repeat);
            var extreme = cursor.Edit(near, Kind.Set, 0, long.MinValue + 1, out result);
            Require(result == long.MinValue && result == extreme.Sum());
            var weak = Forget(cursor, a);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            Require(!weak.IsAlive && cursor.Observe(a) == 14 && cursor.Route == Route.Unknown);
            GC.KeepAlive(cursor);
        }
        Console.WriteLine($"{a.GetType().Name} branching, 3 x 2000 random edits, failure recovery, weak release OK");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static WeakReference Forget(Cursor<long> cursor, IImmutableList<long> a)
    {
        var head = a.Add(8);
        cursor.Observe(head);
        return new WeakReference(head);
    }

    public static void Boundaries()
    {
        var zero = ImmutableList.Create(0L);
        var prefix = new Cursor<long>(Proof.Prefix);
        var both = new Cursor<long>(Proof.Both);
        // Prefix bounds can drift under alternating replacements. Signed bounds shrink again.
        foreach (var c in new[] { prefix, both })
        {
            c.Observe(zero);
            var high = c.Edit(zero, Kind.Set, 0, long.MaxValue, out _);
            var low = c.Edit(high, Kind.Set, 0, 0, out _);
            c.Edit(low, Kind.Set, 0, long.MaxValue, out var result);
            Require(result == long.MaxValue);
        }
        Require(prefix.Route == Route.Uncertain && both.Route == Route.Delta);
        // Equal totals, different order. Moving a row has no delta, yet can throw.
        var good = ImmutableList.Create(long.MaxValue, -1, 1);
        Require(both.Observe(good) == long.MaxValue);
        try { both.Observe(good.SetItem(1, 1).SetItem(2, -1)); throw new Exception("missed order change"); }
        catch (OverflowException) { }
    }
}
