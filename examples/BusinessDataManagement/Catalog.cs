using System.Globalization;

namespace BusinessDataManagement;

internal sealed record Product(int Id, string Name, int Group, int Price, int OnHand);
internal enum Sort { Sku, Name, LowPrice, HighPrice }
internal sealed record Query(string Text = "", int Group = -1, bool InStock = false, Sort Sort = Sort.Sku)
{
    public const int Size = 20;
}
internal readonly record struct Subtotal(int Count, int Available, long Value);
internal sealed record Page(Product[] Rows, Subtotal[] Groups, int Index, int Pages)
{
    internal int Count => Groups.Sum(g => g.Count);
}

// Products never change in this example. All sessions share the indexes, not the reservations.
internal sealed class Catalog
{
    internal const int Size = 100_000;
    internal static readonly string[] Groups = ["Office", "Storage", "Tools", "Lighting", "Travel"];
    private readonly Product[] byId, byName, byPrice;

    internal Catalog(Product[] products)
    {
        if (products.Length != Size || products.Where((p, i) => p.Id != i + 1).Any())
            throw new InvalidDataException("Incomplete catalogue.");
        byId = products;
        byName = products.OrderBy(p => p.Name, StringComparer.Ordinal).ToArray();
        byPrice = products.OrderBy(p => p.Price).ToArray();
    }

    internal Product? Get(int id) => id is >= 1 and <= Size ? byId[id - 1] : null;

    internal Page Search(Book book, Query query, int index)
    {
        var source = query.Sort switch { Sort.Name => byName, Sort.LowPrice or Sort.HighPrice => byPrice, _ => byId };
        string text = query.Text.Trim();
        // The displayed SKU is an identifier. A custom sign must not consume a leading digit.
        if (int.TryParse(text.StartsWith('#') ? text.AsSpan(1) : text.AsSpan(),
            NumberStyles.Integer, CultureInfo.InvariantCulture, out int sku))
        {
            source = Get(sku) is { } match ? [match] : [];
            text = "";
        }
        var totals = new Subtotal[Groups.Length];
        var rows = new List<Product>(Query.Size);
        int n = 0;
        index = Math.Clamp(index, 0, (Size - 1) / Query.Size);
        for (int i = 0; i < source.Length; i++)
        {
            var p = source[query.Sort == Sort.HighPrice ? source.Length - 1 - i : i];
            if (query.Group >= 0 && query.Group != p.Group) continue;
            if (text.Length > 0 && !p.Name.Contains(text, StringComparison.OrdinalIgnoreCase)) continue;
            int available = book.Available(p);
            if (query.InStock && available == 0) continue;
            ref var total = ref totals[p.Group];
            total = new(total.Count + 1, total.Available + available, total.Value + (long)p.Price * available);
            if (n++ / Query.Size == index) rows.Add(p);
        }
        int pages = Math.Max(1, (n + Query.Size - 1) / Query.Size);
        if (index >= pages) return Search(book, query, pages - 1);
        return new([.. rows], totals, index, pages);
    }
}
