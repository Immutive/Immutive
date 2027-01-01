using System.ComponentModel.DataAnnotations;
using System.Globalization;
using BusinessDataManagement;
using Immutive.Invariants;

// One SKU. Order #1 holds 39 units. The remaining unit belongs to the order being edited.
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
const long previousId = 4_000_000_000L;
var catalog = new Catalog(Enumerable.Range(1, Catalog.Size)
    .Select(i => new Product(i, "Sample", 0, 100, 40)).ToArray());
if (Book.Empty.WithOrder(catalog, 1, Checks.For(39), out var other) != null ||
    other.WithOrder(catalog, previousId, Checks.For(1), out var book) != null)
    throw new Exception("Stock setup failed.");
int free = book.Available(catalog.Get(1)!);
int held = book.Orders[previousId].Lines.Single().Quantity;
Checks.Require(free == 0 && held == 1, "Frozen snapshot");

int fits = 0, accepted = 0;
foreach (long id in new[] { previousId, previousId + 1 })
foreach (int quantity in new[] { 0, 1, 2 })
foreach (decimal price in new[] { 500.005m, 500.006m, 500.007m, 500.008m })
foreach (var terms in new[] { Payment.Prepaid, Payment.Invoice })
foreach (bool approved in new[] { false, true })
{
    bool placed = book.WithOrder(catalog, id, Checks.For(quantity), out var next) == null;
    Checks.Require(placed == (id == previousId && quantity == 1), "Stock and line range");
    Checks.Require(placed ? next.Orders[id].Lines.Single().Quantity == quantity &&
        ReferenceEquals(other.Orders[1], next.Orders[1]) && next.Reserved[1] == 40 :
        ReferenceEquals(book, next), "Atomic replacement");

    // The existing app handles stock. Payment approval is an extra proposal policy.
    // Independent lookup on these prices: 500.005 -> 500.00, all others -> 500.01.
    bool paid = terms == Payment.Prepaid || approved || quantity == 0 ||
        (quantity == 1 && price == 500.005m);
    bool ok = Quote.TryCreate(id, previousId, free, held, quantity, price, terms, approved,
        out var quote, out var errors);
    var reasons = errors.Select(e => e.Code == "RangeAttribute" ? "Range(Quantity)" : e.Code).ToHashSet();
    Checks.Require(ok == (placed && paid) && (quote != null) == ok &&
        reasons.Contains("Credit") == !paid &&
        reasons.Contains("Range(Quantity)") == (quantity == 0) &&
        reasons.Contains("Stock") == (quantity > (id == previousId ? 1 : 0)), "Quote and ledger");
    if (placed) fits++;
    if (ok) accepted++;
    Console.WriteLine($"OrderId={id}, PreviousId={previousId}, Free={free}, Held={held}, " +
        $"Quantity={quantity}, Price={price}, Terms={terms}, Approved={approved.ToString().ToLowerInvariant()}" +
        $"|{string.Join(";", reasons)}");
}
Checks.Require(fits == 16 && accepted == 13, "Exhaustive results");

namespace BusinessDataManagement
{
    public enum Payment { Prepaid, Invoice }

    [GenerateInvariantFactory]
    public sealed partial class Quote
    {
        public long OrderId { get; }
        public long PreviousId { get; }
        public int Free { get; }
        public int Held { get; }
        [Range(1, 100)] public int Quantity { get; }
        public decimal Price { get; }
        public Payment Terms { get; }
        public bool Approved { get; }

        [Invariant(nameof(OrderId), nameof(PreviousId), nameof(Free), nameof(Held), nameof(Quantity))]
        private static bool Stock(long id, long previousId, int free, int held, int quantity)
        {
            if (id == previousId) free = checked(free + held);
            return quantity <= free;
        }

        [Invariant(nameof(Quantity), nameof(Price), nameof(Terms), nameof(Approved))]
        private static bool Credit(int quantity, decimal price, Payment terms, bool approved) =>
            terms switch
            {
                Payment.Prepaid => true,
                Payment.Invoice => approved || decimal.Round(quantity * price, 2, MidpointRounding.ToEven) <= 500m,
                _ => false
            };
    }
}
