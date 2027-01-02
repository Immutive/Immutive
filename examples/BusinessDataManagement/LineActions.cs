using Immutive.StructuralView.Editing;

namespace BusinessDataManagement;

// A button belongs to the selection and draft that produced it. A queued click
// must not act on a replacement order or a different set of matching lines.
internal sealed class LineActions : IDisposable
{
    internal sealed class Selection
    {
        internal readonly DraftEditSession Session;
        internal readonly Draft Original;
        internal readonly IReadOnlyList<int> Keys;
        internal readonly int Id, Position;
        internal readonly Product? Product;
        internal readonly int? Quantity;
        internal readonly IReadOnlyList<(EditField<int> Field, int Next)> Increases;
        internal readonly int Matches;
        internal readonly bool Unresolved;
        internal bool WithinLimit => Matches > 0 && Matches == Increases.Count;

        internal Selection(DraftEditSession edit, Catalog products, int selected)
        {
            Session = edit;
            Original = edit.Original;
            var increases = new List<(EditField<int>, int)>();
            Increases = increases;
            var rows = edit.Fields.Lines;
            Keys = rows.Keys();
            if (Keys.Count == 0) return;
            Id = Keys.Contains(selected) ? selected : Keys[0];
            var source = rows.ByKey(Id);
            if (source.Product.TryGetInputValue(out int sku)) Product = products.Get(sku);
            if (source.Quantity.TryGetInputValue(out int value) && !Book.LineTotals.OutsideRange(value))
                Quantity = value;
            for (int i = 0; i < Keys.Count; i++)
            {
                if (Keys[i] == Id) Position = i;
                var line = rows.ByKey(Keys[i]);
                // An unconverted SKU could belong to the group. Never silently skip it.
                if (!line.Product.TryGetInputValue(out int id)) { Unresolved = true; continue; }
                if (id != Product?.Id) continue;
                Matches++;
                if (line.Quantity.TryGetInputValue(out int units) && !Book.LineTotals.OutsideRange(units) &&
                    !Book.LineTotals.OutsideRange(units + 1))
                    increases.Add((line.Quantity, units + 1));
            }
        }
    }

    private readonly DraftEditSession edit;
    private readonly Catalog products;
    private readonly Func<bool> busy;
    private readonly Func<Product, bool> available;
    private int lastId;
    private int? appending;
    private bool disposed;
    internal Selection Current { get; private set; }

    internal LineActions(DraftEditSession edit, Catalog products, Func<bool> busy, Func<Product, bool> available)
    {
        (this.edit, this.products, this.busy, this.available) = (edit, products, busy, available);
        lastId = edit.Original.Lines.Select(l => l.Id).DefaultIfEmpty().Max();
        Current = new(edit, products, 0);
        edit.Changed += Refresh;
    }

    private void Refresh(object? sender, EventArgs args) => Current = new(edit, products, appending ?? Current.Id);
    public void Dispose()
    {
        disposed = true;
        edit.Changed -= Refresh;
    }

    // A field blur can still be in flight when the user chooses another line or
    // adds a catalogue product. Neither operation depends on the previous selection.
    private bool SameOrder(Selection target) => !disposed && !busy() && !edit.IsSaving &&
        target.Session == edit && ReferenceEquals(target.Original, edit.Original);
    private bool Active(Selection target) => target == Current && SameOrder(target);

    internal void Select(Selection target, int id)
    {
        if (SameOrder(target) && target.Keys.Contains(id) && Current.Keys.Contains(id))
            Current = new(edit, products, id);
    }

    internal bool CanAdd(Selection target, Product product) =>
        SameOrder(target) && Current.Keys.Count < Book.Limit && available(product);

    internal void Add(Selection target, Product product)
    {
        if (CanAdd(target, product)) Append(product, 1);
    }

    internal bool CanDuplicate(Selection target) =>
        target == Current && target.Quantity.HasValue && target.Product is { } product && CanAdd(target, product);

    internal void Duplicate(Selection target)
    {
        if (CanDuplicate(target)) Append(target.Product!, target.Quantity!.Value);
    }

    private void Append(Product product, int quantity)
    {
        // Even after wrapping, removed originals still own their keys until commit.
        do
        {
            lastId = lastId == int.MaxValue ? 1 : lastId + 1;
        } while (Current.Keys.Contains(lastId) || edit.Original.Lines.Any(line => line.Id == lastId));
        appending = lastId;
        try { edit.Fields.Lines.Add(new(lastId, product.Id, quantity)); }
        finally { appending = null; }
    }

    internal void Remove(Selection target)
    {
        if (Active(target) && target.Id != 0) edit.Fields.Lines.Remove(target.Id);
    }

    internal bool CanMove(Selection target, int step) => Active(target) && step is -1 or 1 &&
        (uint)(target.Position + step) < (uint)target.Keys.Count;

    internal void Move(Selection target, int step)
    {
        if (CanMove(target, step)) edit.Fields.Lines.Move(target.Id, target.Position + step);
    }

    internal bool CanIncrease(Selection target) => Active(target) && !target.Unresolved && target.WithinLimit;

    internal void Increase(Selection target)
    {
        if (!CanIncrease(target)) return;
        edit.Batch(_ =>
        {
            foreach (var (field, next) in target.Increases) field.Set(next);
        });
    }
}
