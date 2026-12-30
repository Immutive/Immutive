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
    // Products are fixed for this ledger. Only the final replacement may become visible.
    internal static StateMachine<Book, (long Id, Draft Draft)> Replacements(Catalog products) =>
        new(Empty, (before, input) =>
        {
            var error = before.Without(input.Id).Add(products, input.Id, input.Draft, out var candidate);
            return error is null ? Decision<Book>.Accept(candidate) : Decision<Book>.Reject(error);
        });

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

// Each browser circuit has a private cursor. SQLite arbitrates between writers.
internal sealed partial class Ledger
{
    private sealed record Change(long Key, Book Before, Book After);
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
    private readonly StateMachine<Book, (long Id, Draft Draft)> replace;
    private readonly List<Change> changes = [];
    private int cursor;
    internal Book Current { get; private set; }
    internal long Version { get; private set; }
    internal long Selected { get; private set; }
    internal bool CanUndo => cursor > 0;
    internal bool CanRedo => cursor < changes.Count;

    internal Ledger(Store store)
    {
        this.store = store;
        replace = Book.Replacements(store.Catalog);
        (Current, Version) = store.Initial();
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
            (Current, Version, Selected) = (book, version, id);
            changes.Clear();
            cursor = 0;
            Conflict = false;
            return null;
        }
        catch (Exception failure) when (Store.Unavailable(failure)) { return Unavailable; }
        catch (InvalidDataException e) { return e.Message; }
    }

    internal async ValueTask<string?> SaveAsync(long id, Draft draft)
    {
        if (id != 0 && !Current.Orders.ContainsKey(id)) return "Order not found.";
        if (id == 0 && Version == long.MaxValue) return Exhausted;
        if (id == 0) id = checked(Version + 1);
        var change = replace.Step(Current, (id, draft));
        if (!change.Accepted) return change.Error;
        var next = change.State;
        if (Current.Orders.GetValueOrDefault(id) == next.Orders[id])
        {
            try { if (!await store.IsCurrentAsync(Version)) return Stale(); }
            catch (Exception failure) when (Store.Unavailable(failure)) { return Unavailable; }
            catch (InvalidDataException e) { return e.Message; }
            Selected = id;
            return null;
        }
        return await RecordAsync(id, next);
    }

    internal async ValueTask<string?> DeleteAsync(long id) =>
        Current.Orders.ContainsKey(id) ? await RecordAsync(id, Current.Without(id)) : "Order not found.";

    private async ValueTask<string?> RecordAsync(long id, Book next)
    {
        var change = new Change(id, Current, next);
        if (await PublishAsync(id, next, creating: !Current.Orders.ContainsKey(id)) is { } error) return error;
        changes.RemoveRange(cursor, changes.Count - cursor);
        changes.Add(change);
        if (changes.Count > 20) changes.RemoveAt(0);
        cursor = changes.Count;
        return null;
    }

    internal async ValueTask<string?> MoveAsync(int delta)
    {
        if (!(delta == -1 && CanUndo || delta == 1 && CanRedo)) return "No saved change.";
        var change = changes[delta < 0 ? cursor - 1 : cursor];
        if (await PublishAsync(change.Key, delta < 0 ? change.Before : change.After) is { } error) return error;
        cursor += delta;
        return null;
    }

    private async ValueTask<string?> PublishAsync(long id, Book next, bool creating = false)
    {
        // Reject before SQLite promotes version + 1 to REAL and invalidates future reads.
        if (Version == long.MaxValue) return Exhausted;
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
        Current = next;
        Selected = next.Orders.ContainsKey(id) ? id : 0;
        return null;
    }
}
