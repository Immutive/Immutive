using Immutive.Invariants;
#if CONFIG
using ConfigurationEditor;
#else
using BusinessDataManagement;
#endif

internal static class Probe
{
    // Invoke only the existing correctness check, without the benchmark loops.
    internal static void Compare()
    {
#if CONFIG
        var verify = typeof(Comparison).GetMethod("Verify",
            System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!;
        Console.WriteLine($"Comparison.Verify passed {verify.Invoke(null, null)}");
#else
        Comparison.Verify();
        Console.WriteLine("Comparison.Verify passed");
#endif
    }

    internal static void Run()
    {
        int count = 0, granted = 0, lost = 0, diagnostics = 0;
        void Observe(bool expected, bool actual, bool sameErrors)
        {
            count++;
            if (expected && !actual) lost++;
            else if (!expected && actual) granted++;
            else if (!sameErrors) diagnostics++;
        }
#if CONFIG
        // The two-row aggregate can exceed the maximum even with valid rows.
        for (int minimum = 1; minimum <= 64; minimum++)
        for (int capacity = 1; capacity <= 64; capacity++)
        for (int total = 1; total <= 65; total++)
        {
            bool expected = Math.Max(minimum, total) <= capacity;
            bool ok = Budget.TryCreate(minimum, capacity, total, out var value, out var errors);
            if (ok != (value != null) || ok != (errors.Count == 0) ||
                ok && (value!.Minimum, value.Capacity, value.Allocated) != (minimum, capacity, total))
                throw new Exception("Budget shape");
            int i = 0;
            bool match = (total != 65 || Match(errors, i++, "RangeAttribute", "Allocated"))
                && (capacity >= minimum || Match(errors, i++, "Order", "Minimum", "Capacity"))
                && (capacity >= total || Match(errors, i++, "Total", "Allocated", "Capacity"))
                && i == errors.Count;
            Observe(expected, ok, match);
        }
        var atLimit = Settings.Evaluate(new(new(1, 64), [new(41, "A", 33), new(7, "B", 32)]));
        var interior = Settings.Accept(new(new(17, 17), [new(1, "A", 1)]));
        Console.WriteLine($"Settings 33+32 issues={string.Join(',', atLimit.Issues.Select(x => x.Code))} minimum=capacity=17 accepted={interior != null}");
#else
        for (int stock = 0; stock <= 100; stock++)
        for (int held = 0; held <= 100; held++)
        for (int ask = 1; ask <= 100; ask++)
        {
            bool expected = (long)stock - held >= ask;
            bool ok = Allocation.TryCreate(stock, held, ask, out var value, out var errors);
            if (ok != (value != null) || ok != (errors.Count == 0) ||
                ok && (value!.OnHand, value.Reserved, value.Quantity) != (stock, held, ask))
                throw new Exception("Allocation shape");
            bool match = expected ? errors.Count == 0 : errors is
                [{ Code: "Stock", Members: ["Reserved", "Quantity", "OnHand"] }];
            Observe(expected, ok, match);
        }
        using var file = new TestFile();
        var products = new Store(file.Path).Catalog;
        int sku = Enumerable.Range(1, Catalog.Size).First(n => products.Get(n)!.OnHand == 100);
        if (Book.Empty.Add(products, 1, new("A", [new(1, sku, 100)]), out var book) == null)
        {
            var totals = new Book.LineTotals();
            totals.Include(1, sku, 1);
            var issue = totals.Check(products, book).Single();
            Console.WriteLine($"Book sku={sku} reserved=100 requested=1 first={issue.Code} rules={string.Join(',', issue.Rules.Select(r => r.Code))}");
        }
        else Console.WriteLine($"Book sku={sku} rejected reservation of 100");
#endif
        Console.WriteLine($"Bounded inputs={count} gained={granted} lost={lost} diagnosticsOnly={diagnostics}");
    }

#if CONFIG
    private static bool Match(IReadOnlyList<Violation> errors, int i, string code, params string[] members)
        => i < errors.Count && errors[i].Code == code && errors[i].Members.SequenceEqual(members);
#endif
}
