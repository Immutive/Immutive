using BusinessDataManagement;

var catalog = new Catalog(Enumerable.Range(1, Catalog.Size)
    .Select(i => new Product(i, "Sample", 0, 100, 40)).ToArray());
for (int taken = 13; taken <= 14; taken++)
{
    if (Book.Empty.WithOrder(catalog, 1, Checks.For(taken), out var first) != null ||
        first.WithOrder(catalog, 2, Checks.For(9), out var book) != null ||
        book.Reserved[1] != taken + 9 || book.Without(2).Reserved[1] != taken)
        throw new Exception("Replacement setup failed.");
    int count = 0;
    for (int q = 1; q <= 100; q++)
    {
        Draft draft = new("Sample", [new(1, 1, 10), new(2, 2, 2), new(3, 1, q)]);
        var accepted = book.WithOrder(catalog, 2, draft, out var next) == null;
        if (accepted != (q <= (taken == 13 ? 17 : 16)) ||
            accepted != Allocation.TryCreate(40, taken, 10 + q, out _, out _) ||
            (accepted ? next.Reserved[1] != taken + 10 + q || next.Reserved[2] != 2 : !ReferenceEquals(next, book)))
            throw new Exception($"Unexpected result for {taken}, {q}.");
        if (accepted) count++;
    }
    Console.WriteLine($"Other reservations {taken}: {count}/100 additional lines fit.");
}
