using System.Runtime.CompilerServices;
using Immutive.Interning;

[Internable]
public sealed partial record Price(string Code, decimal Amount, double Reading);

[Internable]
public sealed partial record Item(string Label, Price Price);

[Internable]
public sealed partial record Parcel(string? Name, int Count, long Revision, bool Active, float Scale,
    Item? Left, Item? Right);

static class Program
{
    static void Main()
    {
        Preload();
        foreach (bool weak in new[] { false, true })
        {
            Prices(weak);
            Graph(weak);
            ConcurrentImports(weak);
            for (int i = 0; i < 3; i++) Lifetime(weak);
        }
        Console.WriteLine($"PASS .NET {Environment.Version} exact state, nested imports, concurrent publication, lifetime");
    }

    static InterningContext Open(bool weak) =>
        weak ? InterningContext.CreateWeak() : InterningContext.CreateStrong();

    static void Check(bool condition, [CallerArgumentExpression(nameof(condition))] string expression = "")
    {
        if (!condition) throw new Exception(expression);
    }

    static void Preload()
    {
        var batch = InterningContext.CreateStrong();
        var seed = new Price("USD", 1.00m, 0);
        _ = batch.Intern(seed);
        var original = seed with { };
        var raw = new Item("tool", original);
        batch.Intern(raw);
        Check(ReferenceEquals(raw.Price, original));
        var shared = batch.Intern(raw);
        Check(!ReferenceEquals(shared, raw));
        Check(ReferenceEquals(shared.Price, seed));
        Check(ReferenceEquals(shared, batch.Intern(raw with { })));
    }

    static bool Same(Price a, Price b) =>
        StringComparer.Ordinal.Equals(a.Code, b.Code) &&
        decimal.GetBits(a.Amount).AsSpan().SequenceEqual(decimal.GetBits(b.Amount)) &&
        BitConverter.DoubleToInt64Bits(a.Reading) == BitConverter.DoubleToInt64Bits(b.Reading);

    static bool Same(Item? a, Item? b) => a is null || b is null ? a is null && b is null
        : StringComparer.Ordinal.Equals(a.Label, b.Label) && Same(a.Price, b.Price);

    static bool Same(Parcel a, Parcel b) =>
        StringComparer.Ordinal.Equals(a.Name, b.Name) && a.Count == b.Count &&
        a.Revision == b.Revision && a.Active == b.Active &&
        BitConverter.SingleToInt32Bits(a.Scale) == BitConverter.SingleToInt32Bits(b.Scale) &&
        Same(a.Left, b.Left) && Same(a.Right, b.Right);

    // Compare all pairs to the full input state, independently of Equals and generated code.
    static void Verify<T>(T[] inputs, Func<T, T> intern, Func<T, T, bool> same) where T : class
    {
        var actual = inputs.Select(intern).ToArray();
        for (int i = 0; i < inputs.Length; i++)
        {
            Check(same(inputs[i], actual[i]));
            for (int j = 0; j < inputs.Length; j++)
                if (same(inputs[i], inputs[j]) != ReferenceEquals(actual[i], actual[j]))
                    throw new Exception($"{typeof(T).Name} representatives differ from oracle at {i}, {j}");
        }
    }

    static void Prices(bool weak)
    {
        var first = new Price("USD", 1.0m, 0d);
        Price[] inputs =
        [
            first, first with { Amount = 2m }, first with { Code = "usd" },
            first with { Amount = 1.00m }, first with { Reading = -0d },
            first with { Amount = 0m }, first with { Amount = new decimal(0, 0, 0, true, 0) },
            first with { Amount = new decimal(0, 1, 0, false, 0) },
            first with { Amount = new decimal(0, 0, 1, false, 0) },
            first with { Reading = BitConverter.Int64BitsToDouble(0x7ff8000000000001) },
            first with { Reading = BitConverter.Int64BitsToDouble(0x7ff8000000000002) },
            first with { Code = new string(first.Code.AsSpan()) },
        ];
        // Ordinary record equality still merges scale and signed zeros.
        Check(first == inputs[3] && first == inputs[4]);
        Check(!Same(first, inputs[3]) && !Same(first, inputs[4]));
        Verify<Price>(inputs, Open(weak).Intern, Same);
        Array.Reverse(inputs);
        Verify<Price>(inputs, Open(weak).Intern, Same);
    }

    static void Graph(bool weak)
    {
        var a = Open(weak);
        var b = Open(weak);
        try
        {
            a.Intern<Price>(null!);
            throw new Exception("Null root was accepted.");
        }
        catch (ArgumentNullException) { }
        var price = new Price("USD", 1m, 0);
        var localPrice = a.Intern(price);
        var localItem = a.Intern(new Item("tool", localPrice));
        var imported = b.Intern(new Item("tool", price with { }));
        // Distinct seeds ensure this experiment can detect use of the wrong pool.
        // Two contexts may adopt the same reference if given the same input.
        Check(!ReferenceEquals(imported.Price, localPrice));
        var raw = new Parcel(null, 2, 1, true, 0, imported, new Item("tool", price with { }));
        var local = a.Intern(raw);
        Check(ReferenceEquals(raw.Left, imported) && !ReferenceEquals(raw.Left, raw.Right));
        Check(ReferenceEquals(local.Left, localItem) && ReferenceEquals(local.Right, localItem));
        Check(ReferenceEquals(local.Left!.Price, localPrice));
        Check(ReferenceEquals(a.Intern(new Item("spare", imported.Price)).Price, localPrice));
        var foreign = b.Intern(local);
        Check(ReferenceEquals(foreign.Left, imported) && ReferenceEquals(foreign.Right, imported));
        Check(ReferenceEquals(a.Intern(foreign), local));

        // Int64 hashes XOR both halves on these runtimes. Confirm the generated
        // hash really collided before using this pair to check the full comparison.
        var collision = a.Intern(local with { Revision = 1L << 32 });
        Check(collision.Revision == 1L << 32 && !ReferenceEquals(local, collision));
        Check(Hash(local) == Hash(collision));
        Check(ReferenceEquals(local, a.Intern(raw)) && ReferenceEquals(collision, a.Intern(collision with { })));

        var changed = local with { Revision = 2, Right = imported with { Label = "spare" } };
        var second = a.Intern(changed);
        Check(ReferenceEquals(second.Left, localItem) && !ReferenceEquals(second.Right, localItem));
        Check(ReferenceEquals(second.Right!.Price, localPrice));
        // Returning to the original state reuses its reference despite two edits.
        Check(ReferenceEquals(a.Intern(second with { Revision = 1, Right = imported }), local));

        Parcel[] inputs =
        [
            raw, local, foreign, raw with { Name = "" }, raw with { Count = 3 },
            raw with { Revision = 1 + (1L << 32) }, raw with { Active = false },
            raw with { Scale = -0f }, raw with { Scale = BitConverter.Int32BitsToSingle(0x7fc00001) },
            raw with { Scale = BitConverter.Int32BitsToSingle(0x7fc00002) },
            raw with { Left = null }, raw with { Right = null }, raw with { Left = null, Right = null },
            raw with { Left = imported with { Price = price with { Amount = 1.0m } } },
            raw with { Left = imported with { Label = "Tool" } },
            changed, second, changed with { Left = changed.Right, Right = changed.Left }
        ];
        Verify<Parcel>(inputs, a.Intern, Same);
        Verify<Parcel>(inputs, b.Intern, Same);
    }

    static int Hash<T>(T value) where T : class, IInternable<T> => T.StructuralHash(value);

    static void ConcurrentImports(bool weak)
    {
        var destination = Open(weak);
        using var start = new Barrier(4);
        var workers = Enumerable.Range(0, 4).Select(_ => Task.Factory.StartNew(() =>
        {
            var item = Open(weak).Intern(new Item("kit", new Price("EUR", 5.00m, -0d)));
            Check(start.SignalAndWait(TimeSpan.FromSeconds(10)));
            var result = destination.Intern(new Parcel("box", 1, 3, false, 1, item, item));
            destination.Trim();
            Check(ReferenceEquals(result.Left, destination.Intern(item)));
            Check(ReferenceEquals(result.Right!.Price, destination.Intern(item.Price)));
            return result;
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)).ToArray();
        Check(Task.WaitAll(workers, TimeSpan.FromSeconds(15)));
        Check(workers.All(worker => ReferenceEquals(workers[0].Result, worker.Result)));
    }

    sealed record Report(Item Source);
    sealed record Probe(WeakReference Parent, WeakReference Child, WeakReference Result);

    [MethodImpl(MethodImplOptions.NoInlining)]
    static Probe Load(InterningContext context, Func<Item, Report> read, Item duplicate)
    {
        var parent = context.Intern(new Item(duplicate.Label, duplicate.Price with { }));
        var report = read(parent);
        Check(ReferenceEquals(report, read(context.Intern(duplicate))));
        Check(!ReferenceEquals(parent, duplicate));
        return new(new(parent), new(parent.Price), new(report));
    }

    static void Lifetime(bool weak)
    {
        int computations = 0;
        var memo = new ConditionalWeakTable<Item, Report>();
        Report Read(Item item) => memo.GetValue(item, key => { computations++; return new Report(key); });
        var context = Open(weak);
        var duplicate = new Item("kit", new Price("EUR", 5.00m, -0d));
        var probe = Load(context, Read, duplicate);
        for (int pass = 0; pass < 5; pass++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            if (!weak || !(probe.Parent.IsAlive || probe.Child.IsAlive || probe.Result.IsAlive)) break;
        }
        Check(probe.Parent.IsAlive == !weak && probe.Child.IsAlive == !weak && probe.Result.IsAlive == !weak);
        context.Trim();
        var replacement = context.Intern(duplicate);
        Check(Same(replacement, duplicate) && Same(Read(replacement).Source, duplicate));
        Check(computations == (weak ? 2 : 1));
        GC.KeepAlive(context);
        GC.KeepAlive(duplicate);
    }
}
