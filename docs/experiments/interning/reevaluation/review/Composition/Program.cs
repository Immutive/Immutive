using System.Globalization;
using System.Runtime;
using System.Runtime.CompilerServices;
using Catalog;
using Immutive.Interning;
using Immutive.Memoization;

static class Program
{
    // Single-threaded instrumentation. Call counts are not part of the returned value.
    static int calls;
    static string Format(Price p)
    {
        calls++;
        return p.Amount.ToString(CultureInfo.InvariantCulture);
    }

    static void Main()
    {
        Console.WriteLine($".NET {Environment.Version}, server GC {GCSettings.IsServerGC}");
        var batch = InterningContext.CreateStrong();
        var first = batch.Intern(new Quote("A", new Price("EUR", 1.00m)));
        var other = batch.Intern(new Quote("B", new Price("EUR", 1.00m)));
        var changed = batch.Intern(first with { Price = new Price("EUR", 1.0m) });
        var again = batch.Intern(new Quote("A", new Price("EUR", 1.00m)));
        Check(ReferenceEquals(first.Price, other.Price) && !ReferenceEquals(first, other));
        Check(first == changed && !ReferenceEquals(first, changed) && ReferenceEquals(first, again));

        var memo = Memoize.ByIdentity<Price, string>(Format);
        Check(memo.Get(first.Price) == "1.00" && calls == 1);
        Check(memo.Get(other.Price) == "1.00" && calls == 1);
        Check(memo.Get(changed.Price) == "1.0" && calls == 2);
        Check(memo.Get(again.Price) == "1.00" && calls == 2);
        Check(memo.Get(new Price("EUR", 1.00m)) == "1.00" && calls == 3);
        Console.WriteLine("Identity: A, B, corrected, A, unshared. Calls 1, 1, 2, 2, 3");

        // Negative control: the comparer violates this function's input contract.
        var wrong = Memoize.ByValue<Price, string>(Format, EqualityComparer<Price>.Default, 2);
        Check(wrong.Get(first.Price) == "1.00");
        Check(wrong.Get(changed.Price) == "1.00" && calls == 4);
        Check(changed.Price.Amount.ToString(CultureInfo.InvariantCulture) == "1.0");
        Console.WriteLine("Default value comparison reproduced the mistake: 1.00 instead of 1.0");

        // A value memo owns its key even when it uses reference equality.
        var weak = InterningContext.CreateWeak();
        var bounded = Memoize.ByValue<Price, string>(Format, ReferenceEqualityComparer.Instance, 1);
        var retained = Populate(weak, memo, bounded);
        Collect();
        Check(retained.IsAlive && calls == 6);
        Check(bounded.Get(first.Price) == "1.00" && calls == 7); // evicts the only strong owner
        for (int attempt = 0; attempt < 10 && retained.IsAlive; attempt++) Collect();
        Check(!retained.IsAlive);
        weak.Trim();
        var reloaded = weak.Intern(new Price("USD", 2.50m));
        Check(memo.Get(reloaded) == "2.50" && calls == 8);
        Console.WriteLine("Retained by bounded memo, collected after eviction, then computed once on reload");
        GC.KeepAlive(bounded);
        GC.KeepAlive(memo);
        GC.KeepAlive(batch);
        GC.KeepAlive(weak);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static WeakReference Populate(InterningContext context, IdentityMemo<Price, string> identity,
                                  ValueMemo<Price, string> bounded)
    {
        var x = context.Intern(new Price("USD", 2.50m));
        Check(identity.Get(x) == "2.50" && bounded.Get(x) == "2.50");
        return new WeakReference(x);
    }

    static void Collect()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }

    static void Check(bool value, [CallerArgumentExpression(nameof(value))] string? label = null)
    {
        if (!value) throw new Exception(label);
    }
}
