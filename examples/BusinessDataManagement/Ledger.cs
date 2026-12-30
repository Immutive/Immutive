using System.Collections.Immutable;
using Immutive.StateMachines;
using Immutive.StructuralView;
using Immutive.StructuralView.Editing;

namespace BusinessDataManagement;

internal sealed record Book(ImmutableSortedDictionary<long, Order> Orders, ImmutableDictionary<int, int> Reserved)
{
    internal static readonly Book Empty = new(ImmutableSortedDictionary<long, Order>.Empty, ImmutableDictionary<int, int>.Empty);
    internal int Available(Product product) => product.OnHand - Reserved.GetValueOrDefault(product.Id);

    // Release the edited order in a private snapshot. Never publish the intermediate state.
    internal Book Without(long id)
    {
        if (!Orders.TryGetValue(id, out var old)) return this;
        var counts = Reserved;
        foreach (var line in old.Lines)
        {
            int remaining = counts[line.Product] - line.Quantity;
            counts = remaining == 0 ? counts.Remove(line.Product) : counts.SetItem(line.Product, remaining);
        }
        return new(Orders.Remove(id), counts);
    }

    internal const int Limit = 100;
    // Without may return a book in which the old order has already disappeared.
    // A rejected replacement must give the caller the original snapshot instead.
    internal string? WithOrder(Catalog products, long id, Draft draft, out Book result)
    {
        var error = Without(id).Add(products, id, draft, out var candidate);
        result = error == null ? candidate : this;
        return error;
    }

    internal static bool ValidCustomer(string? name) => name is { Length: > 0 and <= 60 } &&
        name == name.Trim() && !name.Any(char.IsControl) && System.Text.Encoding.UTF8.GetString(System.Text.Encoding.UTF8.GetBytes(name)) == name;

    internal string? Add(Catalog products, long id, Draft draft, out Book result)
    {
        result = this;
        if (id <= 0 || Orders.ContainsKey(id) || !ValidCustomer(draft.Customer))
            return "Enter a customer name of up to 60 characters without outer spaces.";
        if (draft.Lines.IsDefaultOrEmpty || draft.Lines.Length > Limit) return "Use 1 to 100 lines.";
        var keys = new HashSet<int>(draft.Lines.Length);
        var totals = new LineTotals();
        foreach (var line in draft.Lines)
        {
            if (line == null || line.Id <= 0 || !keys.Add(line.Id)) return "Each line needs a unique number.";
            if (!totals.Include(line.Id, line.Product, line.Quantity)) return "Use 1 to 100 units per line.";
        }
        var counts = Reserved;
        foreach (var issue in totals.Check(products, this, (sku, units) => counts = counts.SetItem(sku, units)))
            return issue.Message;
        result = new(Orders.Add(id, new(id, draft.Customer, new(draft.Lines))), counts);
        return null;
    }

    // One pass per draft or transaction. Missing quantities make only their SKU indeterminate.
    internal sealed class LineTotals
    {
        private static readonly StructurePath Lines = StructurePath.Root.AppendMember(nameof(Draft.Lines));
        private readonly Dictionary<int, (List<int> Keys, int? Quantity)> totals = [];

        internal static bool OutsideRange(int? quantity)
        {
            return quantity is < 1 or > 100;
        }

        internal bool Include(int key, int? product, int? quantity)
        {
            bool outside = OutsideRange(quantity);
            if (product is int sku)
            {
                if (!totals.TryGetValue(sku, out var group)) group = ([], 0);
                group.Keys.Add(key);
                totals[sku] = (group.Keys, group.Quantity + (outside ? null : quantity));
            }
            return !outside;
        }

        internal sealed record Issue(int Sku, Product? Product, int Available, int? Requested,
            EditTargets Paths, IReadOnlyList<Immutive.Invariants.Violation> Rules)
        {
            internal string Code => Product is null ? "UnknownSku" : Rules[0].Code;
            internal string Message => Product is null ? $"Unknown product #{Sku}." :
                $"#{Sku} · {Product.Name} has {Available} available. The order requests {Requested}.";
        }

        // The commit path can apply each accepted total to a private snapshot. Preview never writes.
        internal IEnumerable<Issue> Check(Catalog products, Book basis, Action<int, int>? reserve = null)
        {
            foreach (var (sku, group) in totals)
            {
                var p = products.Get(sku);
                int taken = basis.Reserved.GetValueOrDefault(sku);
                IReadOnlyList<Immutive.Invariants.Violation> rules = [];
                if (p != null)
                {
                    if (group.Quantity is not int quantity) continue;
                    if (Allocation.TryCreate(p.OnHand, taken, quantity, out _, out rules))
                    {
                        reserve?.Invoke(sku, taken + quantity);
                        continue;
                    }
                }

                string member = p == null ? nameof(Line.Product) : nameof(Line.Quantity);
                yield return new(sku, p, p == null ? 0 : p.OnHand - taken, group.Quantity,
                    EditTargets.Rows(Lines, group.Keys, member), rules);
            }
        }
    }
}

internal sealed record OrderPage(Order[] Rows, int Index, int Pages)
{
    internal const int Size = 50;

    internal static OrderPage Get(Book book, int index)
    {
        int count = book.Orders.Count;
        int pages = Math.Max(1, (count - 1) / Size + 1);
        index = Math.Clamp(index, 0, pages - 1);
        int end = count - index * Size;
        // Reverse the slice, not the full dictionary. IDs need not be contiguous.
        return new([.. book.Orders.Values.Skip(Math.Max(0, end - Size)).Take(Math.Min(Size, end)).Reverse()], index, pages);
    }
}

// Each browser circuit has its own history. SQLite arbitrates between writers.
internal sealed partial class Ledger
{
    internal bool Conflict { get; private set; }
    private string Stale()
    {
        Conflict = !unconfirmedCreate;
        if (unconfirmedCreate) return VerifyCreation;
        return "Another session saved changes. Reload stock to keep your edits if this order is unchanged.";
    }

    internal const string VerifyCreation = "The new order might already be saved. Copy your edits and refresh the browser. Check saved orders before entering it again.";
    internal const string CreateUnavailable = "Storage unavailable. The new order is unconfirmed. Try Save again. If the revision changed, the app will stop the retry.";
    private bool unconfirmedCreate;
    private const string Exhausted = "Revision limit reached. The database is read-only.";
    private const string Unavailable = "Storage unavailable. Check the database and retry.";
    private readonly Store store;
    private const int HistoryLimit = 20;
    private History<(long Key, Book Book)> history;
    internal Book Current => history.Current.Book;
    internal long Version { get; private set; }
    internal long Selected { get; private set; }
    internal bool CanUndo => history.CanUndo;
    internal bool CanRedo => history.CanRedo;

    internal Ledger(Store store)
    {
        this.store = store;
        (var book, Version) = store.Initial();
        history = new((0, book), HistoryLimit);
    }

    internal async ValueTask<string?> ReloadAsync(long id)
    {
        try
        {
            var (book, version) = await store.ReloadAsync();
            // A new order has no original key for the comparison below. A lost reply may
            // mean this very draft advanced the revision. Never rebase it on a new one.
            if (unconfirmedCreate && version != Version)
            {
                Conflict = false;
                return VerifyCreation;
            }
            if (id != 0 && (!Current.Orders.TryGetValue(id, out var original) || original != book.Orders.GetValueOrDefault(id)))
                return "This order changed or was deleted. Copy your edits before refreshing the browser.";
            history = new((0, book), HistoryLimit);
            (Version, Selected) = (version, id);
            Conflict = false;
            return null;
        }
        catch (Exception failure) when (Store.Unavailable(failure)) { return Unavailable; }
        catch (InvalidDataException e) { return e.Message; }
    }

    internal async ValueTask<string?> SaveAsync(long id, Draft draft)
    {
        bool creating = id == 0;
        if (creating && Version == long.MaxValue) return Exhausted;
        if (creating) id = checked(Version + 1);
        else if (!Current.Orders.ContainsKey(id)) return "Order not found.";
        var error = Current.WithOrder(store.Catalog, id, draft, out var next);
        if (error != null) return error;
        if (Current.Orders.GetValueOrDefault(id) == next.Orders[id])
        {
            try { if (!await store.IsCurrentAsync(Version)) return Stale(); }
            catch (Exception failure) when (Store.Unavailable(failure)) { return Unavailable; }
            catch (InvalidDataException e) { return e.Message; }
            Selected = id;
            return null;
        }
        return await PublishAsync(id, history.Record((id, next)), creating);
    }

    internal async ValueTask<string?> DeleteAsync(long id)
    {
        if (!Current.Orders.ContainsKey(id)) return "Order not found.";
        var next = Current.Without(id);
        return await PublishAsync(id, history.Record((id, next)));
    }

    internal async ValueTask<string?> MoveAsync(int delta)
    {
        var candidate = history.Move(delta);
        if (candidate is null) return "No saved change.";
        // Each snapshot carries the key of the order that produced it.
        long id = delta < 0 ? history.Current.Key : candidate.Current.Key;
        return await PublishAsync(id, candidate);
    }

    private async ValueTask<string?> PublishAsync(long id, History<(long Key, Book Book)> candidate, bool creating = false)
    {
        // Reject before SQLite promotes version + 1 to REAL and invalidates future reads.
        if (Version == long.MaxValue) return Exhausted;
        var next = candidate.Current.Book;
        try
        {
            if (!await store.WriteAsync(Version, id, next))
                return Stale();
        }
        catch (Exception failure) when (Store.Unavailable(failure))
        {
            if (!creating) return Unavailable;
            unconfirmedCreate = true;
            return CreateUnavailable;
        }
        // A successful compare-and-swap proves no earlier write consumed this revision.
        unconfirmedCreate = false;
        Version++;
        history = candidate;
        Selected = next.Orders.ContainsKey(id) ? id : 0;
        return null;
    }
}
