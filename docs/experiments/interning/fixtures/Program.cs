using Interning;
using System.Runtime.CompilerServices;

namespace Samples;

internal static class Check
{
    internal static void That(bool condition, [CallerArgumentExpression(nameof(condition))] string? expression = null)
    {
        if (!condition) throw new InvalidOperationException(expression);
    }

    internal static T Throws<T>(Action body) where T : Exception
    {
        try { body(); }
        catch (T error) { return error; }
        throw new InvalidOperationException($"Expected {typeof(T)}");
    }

    public static void Main(string[] args)
    {
        if (args is ["measure"]) { Timings.Run(); return; }
        if (args is ["reload"]) { Timings.Reload(); return; }
        if (args.Length != 0) throw new ArgumentException("Expected no arguments, measure or reload");
        foreach (var c in new[] { InterningContext.CreateStrong(), InterningContext.CreateWeak() })
        {
            GeneralFactory(c);
            Invariants.Verify(c);
            Collections.Verify(c);
            Persistence.Verify(c);
        }
        Console.WriteLine("PASS factory, Invariants, ValueCollections, JSON, update, restore (Strong + Weak)");
    }

    private static void GeneralFactory(InterningContext c)
    {
        var supplier = new Vendor.Supplier<Price>(Price.Create);
        Price Call() => c.Intern(supplier.Quote("GBP"));
        var a = Call();
        That(ReferenceEquals(a, Call()));
        supplier.Surcharge = 1;
        That(Call().Amount == 2m);
        supplier.Open = false;
        Throws<InvalidOperationException>(() => Call());
        That(supplier.Calls == 4);

        var policy = new Policy();
        var b = Price.CreateInterned(c, " GBP ", 1, 0, policy);
        That(ReferenceEquals(a, b) && policy.Trace == "name,amount");
        policy.Open = false;
        That(!Price.TryCreateInterned(c, "GBP", 1, 0, policy, out var missing) && missing is null);
        Throws<ArgumentException>(() => Price.CreateInterned(c, "GBP", 1, 0, policy));
        That(policy.Trace == "name,amount,name,amount,name,amount");
        Throws<ArgumentNullException>(() => Price.CreateInterned(c, null!, 1, 0, policy));
        That(policy.Trace.EndsWith(",name", StringComparison.Ordinal));
        policy.Open = true;
        policy.Surcharge = 1;
        That(Price.CreateInterned(c, "GBP", 1, 0, policy).Amount == 2);
        var cents = Price.CreateInterned(c, "GBP", 1.00m, 0);
        That(cents.Equals(a) && !ReferenceEquals(a, cents));
        That(!ReferenceEquals(a, Price.CreateInterned(c, "GBP", 1, -0d)));
        var item = Item.Create(null, cents);
        That(ReferenceEquals(c.Intern(item), Item.CreateInterned(c, null, cents)));
        That(!ReferenceEquals(item, Item.CreateInterned(c, "", cents)));
        Race.Check(c);
    }
}
