using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace BusinessDataManagement;

// Same immutable output fields, failure result, value equality and business rule.
// No diagnostic list is required by the consumer. The generated factory still builds one.
internal sealed record PlainAllocation
{
    public int OnHand { get; }
    public int Reserved { get; }
    public int Quantity { get; }

    private PlainAllocation(int onHand, int reserved, int quantity) =>
        (OnHand, Reserved, Quantity) = (onHand, reserved, quantity);

    public static bool TryCreate(int onHand, int reserved, int quantity, out PlainAllocation? result)
    {
        result = null;
        if (onHand is < 0 or > 100 || reserved is < 0 or > 100 ||
            quantity is < 1 or > 100 || reserved + quantity > onHand) return false;
        result = new(onHand, reserved, quantity);
        return true;
    }
}

internal static class Comparison
{
    internal static void Verify()
    {
        int[] edges = [int.MinValue, -1, 0, 1, 2, 40, 98, 99, 100, 101, int.MaxValue];
        foreach (int stock in edges)
        foreach (int held in edges)
        foreach (int ask in edges)
        {
            // Independent subtraction in long, including values outside the input ranges.
            bool expected = stock is >= 0 and <= 100 && held >= 0 && ask > 0 && (long)stock - held >= ask;
            bool actual = Allocation.TryCreate(stock, held, ask, out var a, out _);
            bool plain = PlainAllocation.TryCreate(stock, held, ask, out var b);
            Checks.Require(actual == expected && plain == expected &&
                (expected ? (a!.OnHand, a.Reserved, a.Quantity) == (stock, held, ask) &&
                            (b!.OnHand, b.Reserved, b.Quantity) == (stock, held, ask)
                          : a is null && b is null), "Stock boundaries");
        }
    }

    private const int N = 100_000;
    private static object? sink;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Exercise(bool generated, int invalidEvery)
    {
        int successes = 0;
        for (int i = 0; i < N; i++)
        {
            int available = 1 + i % 100;
            int request = invalidEvery > 0 && i % invalidEvery == 0 ? available + 1 : available;
            if (generated)
            {
                if (Allocation.TryCreate(100, 100 - available, request, out var row, out _)) successes++;
                sink = row;
            }
            else
            {
                if (PlainAllocation.TryCreate(100, 100 - available, request, out var row)) successes++;
                sink = row;
            }
        }
        return successes;
    }

    internal static void Measure(string name, int round, Action action)
    {
        long start = GC.GetAllocatedBytesForCurrentThread();
        long t = Stopwatch.GetTimestamp();
        action();
        var dt = Stopwatch.GetElapsedTime(t);
        long bytes = GC.GetAllocatedBytesForCurrentThread() - start;
        if (round >= 0) Console.WriteLine($"{name},{round},{dt.TotalNanoseconds:F0},{bytes}");
    }

    // sessions.py supplies the same saved database as the browser. Keep all six
    // books alive, excluding the product catalogue and UI from retained bytes.
    internal static void Readers(string path)
    {
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
        for (int r = -1; r < 4; r++)
        for (int k = 0; k < 2; k++)
            MeasureBooks(new Store(path), r, ((k + r) & 1) == 0);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void MeasureBooks(Store store, int round, bool force)
    {
        var books = new Book[6];
        var samples = new (int Rows, double Ms, long Bytes, long Retained)[6];
        long start = GC.GetTotalMemory(true);
        for (int i = 0; i < books.Length; i++)
        {
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            long t = Stopwatch.GetTimestamp();
            (books[i], var version) = store.Read(out var rows, force);
            var elapsed = Stopwatch.GetElapsedTime(t);
            long delta = GC.GetAllocatedBytesForCurrentThread() - allocated;
            samples[i] = (rows, elapsed.TotalMilliseconds, delta, GC.GetTotalMemory(true) - start);
            Checks.Require(version == 1001 && rows == (force || i == 0 ? 1001 : 0) &&
                books[i].Orders.Count == 1001 && books[i].Reserved.Count == 10010 &&
                books[i].Orders.SequenceEqual(books[0].Orders), "All orders survive sharing");
        }
        if (round >= 0)
            for (int i = 0; i < samples.Length; i++)
            {
                var (rows, ms, bytes, retained) = samples[i];
                Console.WriteLine($"read,{round},{(force ? "full" : "shared")},{i + 1},{rows},{ms:F3},{bytes},{retained}");
            }
        GC.KeepAlive(books);
        GC.KeepAlive(store);
    }

    internal static void Snapshots()
    {
        using var file = new TestFile();
        var products = new Store(file.Path).Catalog;
        Console.WriteLine("rows,changes,mode,round,ns,bytes,shared");
        foreach (int n in new[] { 10, Book.Limit })
        foreach (int count in new[] { 0, 1, 8 })
        {
            var initial = new Draft("Sales", [.. Enumerable.Range(1, n).Select(i => new Line(i, 1 + (i - 1) * 101, 1))]);
            Checks.Require(Book.Empty.Add(products, 1, initial, out var prior) is null, "Initial order");
            var current = prior.Orders[1];
            var input = current.Edit();
            var edit = Draft.StructureSchema.BeginEdit(input);
            edit.Batch(f =>
            {
                for (int id = 1; id <= count; id++) f.Lines.ByKey(id).Quantity.Set(2);
            });
            var released = prior.Without(1);
            Checks.Require(edit.TryBuild(out var candidate, out _) && candidate.Customer == input.Customer &&
                released.Add(products, 1, candidate, out var updated) is null && updated.Reserved.Count == n &&
                current.Lines.All(l => updated.Reserved[l.Product] == (l.Id <= count ? 2 : 1)), "Updated reservations");
            SnapshotComparison.Run(input, current.Lines, count,
                () => edit.TryBuild(out var draft, out var error) ? draft : throw error!,
                d => d.Lines, l => l.Id, l => l with { Quantity = 2 }, d =>
                {
                    if (released.Add(products, 1, d, out var next) is { } error) throw new InvalidOperationException(error);
                    return next.Orders[1].Lines;
                });
            Checks.Require(prior.Reserved.Count == n && prior.Reserved.Values.All(x => x == 1), "Previous reservations");
        }
    }

    public static void Run()
    {
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
        Verify();
        Console.WriteLine("operation,round,ns,bytes");
        for (int r = -2; r < 15; r++)
        foreach (int every in new[] { 0, 10 })
        for (int k = 0; k < 2; k++)
        {
            bool generated = ((k + r) & 1) == 0;
            Measure((generated ? "generated" : "plain") + every, r, () =>
                Checks.Require(Exercise(generated, every) == (every == 0 ? N : N - N / every), "Result count"));
        }

        using var file = new TestFile();
        Store store = null!;
        Measure("seed", 0, () => store = new Store(file.Path));
        var book = new Ledger(store);
        var lines = new Draft("Sales", [.. Enumerable.Range(1, 100).Select(i => new Line(i, 1 + (i - 1) * 101, 1))]);
        for (int r = -2; r < 15; r++)
        {
            Measure("reload", r, () => { var fresh = new Store(file.Path); sink = new Ledger(fresh); });
            Measure("browse", r, () => sink = store.Catalog.Search(book.Current, new(Sort: Sort.HighPrice), 20));
            Measure("filter", r, () => sink = store.Catalog.Search(book.Current, new("slate", InStock: true), 0));
            var candidate = lines with { Customer = $"Order {r}" };
            Measure("save100", r, () => Checks.Require(book.Save(book.Selected, candidate) == null, "Save lines"));
        }
        // Unique, disjoint groups of ten. Every order is an independent durable transaction.
        var bulk = Enumerable.Range(10200, 20000).Where(sku => store.Catalog.Get(sku)!.OnHand > 0)
            .Take(10000).Chunk(10).Select((items, i) => new Draft($"Bulk {i}",
                [.. items.Select((sku, pos) => new Line(pos + 1, sku, 1))])).ToArray();
        Measure("save1000orders", 0, () =>
        {
            foreach (var item in bulk) Checks.Require(book.Save(0, item) == null, "Batch insert");
        });
        for (int r = 0; r < 5; r++)
        {
            Ledger read = null!;
            Measure("reopen1001orders", r, () => read = new Ledger(new Store(file.Path)));
            Checks.Require(read.Current.Orders.SequenceEqual(book.Current.Orders) &&
                read.Current.Reserved.Count == 10100, "Bulk round trip");
            Measure("browse1001orders", r, () => sink = store.Catalog.Search(read.Current, new(), 0));
        }
        using var process = Process.GetCurrentProcess();
        Console.Error.WriteLine($"File {new FileInfo(file.Path).Length} B, peak working set {process.PeakWorkingSet64} B.");
        GC.KeepAlive(sink);
    }
}
