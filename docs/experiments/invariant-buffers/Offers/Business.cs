using BusinessDataManagement;

namespace Trial;

internal static class Workload
{
    internal static void Run()
    {
        using var file = new TestFile();
        var products = new Store(file.Path).Catalog;
        if (Book.Empty.WithOrder(products, 1, new("A", [new(1, 1, 36)]), out var other) != null ||
            other.WithOrder(products, 2, new("B", [new(41, 1, 4)]), out var basis) != null)
            throw new InvalidOperationException("Seed data changed");

        var draft = new Draft("B", [new(41, 1, 4), new(7, 1, 1), new(8, 1, 1)]);
        Book? Change(int row, int n)
        {
            var next = draft with { Lines = draft.Lines.SetItem(row, draft.Lines[row] with { Quantity = n }) };
            if (basis.WithOrder(products, 2, next, out var book) == null) return book;
            if (!ReferenceEquals(basis, book)) throw new InvalidOperationException("Original order lost");
            return null;
        }
        Compare.Nearest("business", 1, 100, 4, n => Change(0, n),
            b => b.Orders[2].Lines[0].Quantity, 2, 4);
        // Neither of the two one-unit rows can repair this order on its own.
        Compare.Impossible(1, 100, n => Change(1, n));
        Compare.Impossible(1, 100, n => Change(2, n));
        if (basis.Reserved[1] != 40 || basis.Orders[2].Lines.Count != 1) throw new InvalidOperationException();
    }
}
