using System.ComponentModel.DataAnnotations;
using BusinessDataManagement;
using Immutive.Invariants;

// Twenty positive quantities fit in 21 units only when at most one line is doubled.
// Also try raising each line of the unique proposal by one.
static IEnumerable<int[]> Candidates()
{
    var units = Enumerable.Repeat(1, 20).ToArray();
    yield return units;
    for (int i = 0; i < units.Length; i++)
    {
        var doubled = units.ToArray();
        doubled[i]++;
        yield return doubled;
        var excess = doubled.ToArray();
        excess[0]++;
        yield return excess;
    }
}

var catalog = new Catalog(Enumerable.Range(1, Catalog.Size)
    .Select(i => new Product(i, "Sample", 0, 100, 40)).ToArray());
foreach (int reserved in new[] { 19, 20 })
{
    if (Book.Empty.WithOrder(catalog, 1, Checks.For(reserved), out var other) != null ||
        other.WithOrder(catalog, 2, Checks.For(9), out var book) != null ||
        book.Without(2).Reserved[1] != reserved)
        throw new Exception("Replacement setup failed.");

    int orders = 0, proposals = 0;
    foreach (var q in Candidates())
    {
        var lines = q.Select((n, i) => new Line(i + 1, 1, n)).ToList();
        lines.Insert(1, new Line(21, 2, 2));
        var draft = new Draft("Sample", [.. lines]);
        bool fits = book.WithOrder(catalog, 2, draft, out var next) == null;
        bool proposal = Batch.TryCreate(reserved,
            q[0], q[1], q[2], q[3], q[4], q[5], q[6], q[7], q[8], q[9],
            q[10], q[11], q[12], q[13], q[14], q[15], q[16], q[17], q[18], q[19],
            out _, out var errors);

        Checks.Require(fits == (reserved + q.Sum() <= 40) &&
            fits == Allocation.TryCreate(40, reserved, q.Sum(), out _, out _), "Stock boundary");
        Checks.Require(proposal == (reserved == 19 && q[0] == 2 && q.Skip(1).All(n => n == 1)) &&
            errors.Any(e => e.Code == "First") == (q[0] == 1) &&
            errors.Any(e => e.Code == "Fits") == !fits, "Separate the requested minimum from stock");
        Checks.Require(book.Reserved[1] == reserved + 9 && !book.Reserved.ContainsKey(2) &&
            (fits ? next.Reserved[1] == reserved + q.Sum() && next.Reserved[2] == 2 &&
                next.Orders[2].Lines.SequenceEqual(draft.Lines) && next.Orders[1] == other.Orders[1]
                : ReferenceEquals(book, next)), "Atomic replacement");
        if (fits) orders++;
        if (proposal) proposals++;
    }
    Checks.Require(orders == (reserved == 19 ? 21 : 1) && proposals == (reserved == 19 ? 1 : 0),
        "All feasible replacements and proposals");
    Console.WriteLine($"Reserved={reserved} Book={orders} Batch={proposals}");
}

// If either upper bound is removed, unchecked addition can wrap and pass Stock.
foreach (var (r, q, member) in new[] { (int.MaxValue, 28, "Reserved"), (13, int.MaxValue, "Quantity") })
    Checks.Require(!Allocation.TryCreate(40, r, q, out _, out var errors) &&
        errors is [{ Code: "RangeAttribute" } error] && error.Members.Single() == member, "Int32 addition");

namespace BusinessDataManagement
{
    // An experiment-specific projection of one SKU, with an extra customer request.
    [GenerateInvariantFactory]
    public sealed partial class Batch
    {
        public int Reserved { get; }
        [Range(1, 100)] public int L1 { get; }
        [Range(1, 100)] public int L2 { get; }
        [Range(1, 100)] public int L3 { get; }
        [Range(1, 100)] public int L4 { get; }
        [Range(1, 100)] public int L5 { get; }
        [Range(1, 100)] public int L6 { get; }
        [Range(1, 100)] public int L7 { get; }
        [Range(1, 100)] public int L8 { get; }
        [Range(1, 100)] public int L9 { get; }
        [Range(1, 100)] public int L10 { get; }
        [Range(1, 100)] public int L11 { get; }
        [Range(1, 100)] public int L12 { get; }
        [Range(1, 100)] public int L13 { get; }
        [Range(1, 100)] public int L14 { get; }
        [Range(1, 100)] public int L15 { get; }
        [Range(1, 100)] public int L16 { get; }
        [Range(1, 100)] public int L17 { get; }
        [Range(1, 100)] public int L18 { get; }
        [Range(1, 100)] public int L19 { get; }
        [Range(1, 100)] public int L20 { get; }

        [Invariant(nameof(L1))]
        private static bool First(int x) => x >= 2;

        [Invariant(nameof(Reserved), nameof(L1), nameof(L2), nameof(L3), nameof(L4), nameof(L5),
            nameof(L6), nameof(L7), nameof(L8), nameof(L9), nameof(L10),
            nameof(L11), nameof(L12), nameof(L13), nameof(L14), nameof(L15),
            nameof(L16), nameof(L17), nameof(L18), nameof(L19), nameof(L20))]
        private static bool Fits(int reserved, int l1, int l2, int l3, int l4, int l5,
            int l6, int l7, int l8, int l9, int l10, int l11, int l12, int l13, int l14, int l15,
            int l16, int l17, int l18, int l19, int l20) =>
            reserved + l1 + l2 + l3 + l4 + l5 + l6 + l7 + l8 + l9 + l10 +
            l11 + l12 + l13 + l14 + l15 + l16 + l17 + l18 + l19 + l20 <= 40;
    }
}
