using Immutive.ValueCollections;

namespace BusinessDataManagement;

// Optional comparison only. The ledger still reserves units, not line occurrences.
internal static partial class OrderIndexes
{
    private readonly record struct Entry(long OrderId, int LineId, int Sku, int Quantity);

    private static Book SavedOrders()
    {
        using var file = new TestFile();
        var store = new Store(file.Path);
        var ledger = new Ledger(store);
        var products = Enumerable.Range(1, Catalog.Size)
            .Where(id => store.Catalog.Get(id)!.OnHand >= 60).Take(900).ToArray();
        for (int i = 0; i < 1000; i++)
        {
            // Ten orders share nine products. The first and last lines repeat one SKU.
            var lines = Enumerable.Range(0, 10).Select(j =>
                new Line(j + 1, products[i % 100 * 9 + j % 9], 1 + (i / 100 + j) % 3));
            Checks.Require(ledger.Save(0, new($"Customer {i % 100}", [.. lines])) is null, "Save order");
        }
        var (book, version) = store.Read(out int fetched, force: true);
        Checks.Require(version == 1000 && fetched == 1000 && book.Orders.SequenceEqual(ledger.Current.Orders),
            "Round trip saved orders");
        return book;
    }

    internal static void Run()
    {
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
        var book = SavedOrders();
        var expected = new Dictionary<int, List<Entry>>();
        foreach (var order in book.Orders.Values)
        foreach (var line in order.Lines)
        {
            if (!expected.TryGetValue(line.Product, out var group)) expected.Add(line.Product, group = []);
            group.Add(new(order.Id, line.Id, line.Product, line.Quantity));
        }

        var rows = book.Orders.Values.SelectMany(order => order.Lines.Select(line =>
            new Entry(order.Id, line.Id, line.Product, line.Quantity))).ToArray();
        const int absent = Catalog.Size;
        Checks.Require(rows.Length == 10000 && expected.Count == 900 && !expected.ContainsKey(absent) &&
            book.Reserved.Count == expected.Count && book.Reserved.Values.Sum() == 19900 &&
            expected.Values.Count(lines => lines.Count == 20) == 100,
            "Repeated products, missing SKU and non-unit quantities");

        void Groups<T>(T index, int distinct, Func<T, int, IEnumerable<Entry>> get)
        {
            Checks.Require(distinct == expected.Count && !get(index, absent).Any(), "Group keys");
            foreach (var (sku, lines) in expected)
            {
                int i = 0, units = 0;
                foreach (var row in get(index, sku))
                {
                    Checks.Require(i < lines.Count && row == lines[i], "Ordered lines with duplicates");
                    i++;
                    units += row.Quantity;
                }
                Checks.Require(i == lines.Count && units == book.Reserved[sku], "Reserved units by SKU");
            }
        }

        void Counts<T>(T index, int distinct, Func<T, int, int> get)
        {
            Checks.Require(distinct == expected.Count && get(index, absent) == 0, "Frequency keys");
            foreach (var (sku, lines) in expected)
                Checks.Require(get(index, sku) == lines.Count, "Line occurrences by SKU");
        }

        Console.WriteLine("index,method,phase,round,ns,bytes");
        Compare(
            Case("groups,linq", () => rows.ToLookup(r => r.Sku),
                x => Groups(x, x.Count, static (map, sku) => map[sku])),
            Case("groups,composed", () => rows.GroupBy(r => r.Sku).ToValueDictionary(g => g.Key, g => g.ToValueArray()),
                x => Groups(x, x.Count, static (map, sku) => map.TryGetValue(sku, out var group) ? group : ValueArray<Entry>.Empty)),
            Case("groups,lookup", () => rows.ToValueLookup(r => r.Sku),
                x => Groups(x, x.Count, static (map, sku) => map[sku])));
        Compare(
            Case("lines,linq", () => rows.CountBy(r => r.Sku).ToDictionary(),
                x => Counts(x, x.Count, static (map, sku) => map.GetValueOrDefault(sku))),
            Case("lines,composed", () => rows.CountBy(r => r.Sku).ToValueDictionary(),
                x => Counts(x, x.Count, static (map, sku) => map.TryGetValue(sku, out int n) ? n : 0)),
            Case("lines,multiset", () => rows.Select(r => r.Sku).ToValueMultiSet(),
                x => Counts(x, x.DistinctCount, static (bag, sku) => bag.CountOf(sku))));
    }

    private static Action<int> Case<T>(string name, Func<T> build, Action<T> verify)
    {
        verify(build());
        return round =>
        {
            T index = default!;
            Comparison.Measure(name + ",build", round, () => index = build());
            Comparison.Measure(name + ",verify", round, () => verify(index));
        };
    }

    private static void Compare(params Action<int>[] cases)
    {
        // All six orders of the three methods, repeated three times after warm-up.
        for (int round = -3; round < 18; round++)
        for (int i = 0; i < 3; i++)
            cases[(round + 3 + (round % 2 == 0 ? i : 2 - i)) % 3](round);
    }
}
