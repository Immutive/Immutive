using BusinessDataManagement;
using System.Globalization;
using System.Text.Json;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
using var db = new TempStore();
var catalog = db.Store.Catalog;
var book = Book.Empty;
var loaded = book.WithOrder(catalog, 1, new Draft("Sample", [new Line(1, 120, 1)]), out var reserved);
if (loaded != null) throw new Exception(loaded);
var conditions = new[] { ("neutral", "+", "-"), ("positive", "1", "-"), ("negative", "+", "1"),
                         ("prefix", "01", "-"), ("zero", "0", "-"), ("custom", "p", "m") };
foreach (var (env, positive, negative) in conditions)
{
    var culture = (CultureInfo)CultureInfo.InvariantCulture.Clone();
    culture.NumberFormat.PositiveSign = positive;
    culture.NumberFormat.NegativeSign = negative;
    CultureInfo.CurrentCulture = culture;
    foreach (int wanted in new[] { 1, 10, 20, 101, 120, 1200, 100000, 100001 })
    foreach (var text in new[] { $"{wanted}", $"#{wanted}", $"  #0{wanted}  " })
    foreach (bool held in new[] { false, true })
    foreach (int mode in new[] { 0, 1, 2 })
    {
        var state = held ? reserved : book;
        var item = catalog.Get(wanted);
        int category = mode == 1 ? ((item?.Group ?? 0) + 1) % 5 : -1;
        int stock = item?.OnHand - (held && wanted == 120 ? 1 : 0) ?? 0;
        bool present = item != null && mode != 1 && (mode != 2 || stock > 0);
        var p = catalog.Search(state, new(text, category, mode == 2, Sort.HighPrice), 4);
        int id = p.Rows.Length == 1 ? p.Rows[0].Id : p.Rows.Length == 0 ? 0 : -1;
        int expected = present ? wanted : 0;
        bool groups = p.Groups.Length == 5 && p.Groups.Select((s,i) => s == (present && i == item!.Group
            ? new Subtotal(1, stock, (long)item.Price * stock) : default)).All(x => x);
        bool ok = p.Pages == 1 && p.Index == 0 && id == expected && p.Count == (present ? 1 : 0) && groups;
        Console.WriteLine(JsonSerializer.Serialize(new { env, text, held, mode, expected, id, count=p.Count, groups, ok }));
    }
    // Keep these probes apart from the promised exact-number domain.
    foreach (var text in new[] { "+120", "#+120", "# 120", "#p120", "Slate", "abc xyz" })
    {
        var p = catalog.Search(book, new(text), 0);
        Console.WriteLine(JsonSerializer.Serialize(new { env, text, control=true, count=p.Count,
            first = p.Rows.FirstOrDefault()?.Id }));
    }
}
sealed class TempStore : IDisposable
{
    private readonly string file;
    internal readonly Store Store;
    internal TempStore() { file=Path.GetTempFileName(); Store=new(file); }
    public void Dispose() => File.Delete(file);
}
