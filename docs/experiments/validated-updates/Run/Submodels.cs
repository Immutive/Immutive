using BusinessDataManagement;
using ConfigurationEditor;
using Immutive.StructuralView;
using Immutive.StructuralView.Editing;

[assembly: System.Reflection.AssemblyMetadata("P4a.Update", "BusinessDataManagement.Allocation")]

namespace P4a;

[GenerateStructureSchema("budget"), GenerateStructureEdits]
public sealed record BudgetInput(Budget Pool);
[GenerateStructureSchema("stock"), GenerateStructureEdits]
public sealed record StockInput(Allocation Stock);

internal static partial class ChangeBudget
{
    [TypedUpdates.Generate]
    private static Budget? Build(Budget original, int Minimum, int Capacity, int Allocated, out string? error)
    {
        error = Budget.TryCreate(Minimum, Capacity, Allocated, out var value, out var failures)
            ? null : failures[0].Code;
        return value;
    }
}

internal static partial class ChangeStock
{
    [TypedUpdates.Generate]
    private static Allocation? Build(Allocation original, int OnHand, int Reserved, int Quantity, out string? error)
    {
        error = Allocation.TryCreate(OnHand, Reserved, Quantity, out var value, out var failures)
            ? null : failures[0].Code;
        return value;
    }
}

// These probes use inputs from the real aggregations. Do not prevalidate and then
// repeat that work in Settings.Accept or Book.Add during end-to-end measurements.
internal static class Submodels
{
    private static Budget? Edit(Budget original, int capacity, int sum)
    {
        var edit = BudgetInput.StructureSchema.BeginEdit(new(original), validation:false);
        edit.Batch(f => { f.Pool.Capacity.Set(capacity); f.Pool.Allocated.Set(sum); });
        return edit.TryBuild(out var input, out _) ? input.Pool : null;
    }

    internal static Budget? Pool(Mode mode, Budget original, int capacity, int sum)
    {
        switch (mode)
        {
            case Mode.A: return PoolProbe.Revise(original, capacity, sum);
            case Mode.B: return ChangeBudget.From(original).SetCapacity(capacity).SetAllocated(sum).Commit(out _);
            case Mode.C: return Budget.TryCreate(original.Minimum, capacity, sum, out var result, out _) ? result : null;
            case Mode.D: return Edit(original, capacity, sum);
            default: throw new ArgumentException();
        }
    }

    private static Allocation? Edit(Allocation original, int quantity)
    {
        var edit = StockInput.StructureSchema.BeginEdit(new(original), validation:false);
        edit.Batch(f => f.Stock.Quantity.Set(quantity));
        return edit.TryBuild(out var input, out _) ? input.Stock : null;
    }

    internal static Allocation? Stock(Mode mode, Allocation original, int quantity)
    {
        switch (mode)
        {
            case Mode.A: return new AllocationUpdate().WithQuantity(quantity).TryApply(original, out _, out _);
            case Mode.B: return ChangeStock.From(original).SetQuantity(quantity).Commit(out _);
            case Mode.C: return Allocation.TryCreate(original.OnHand, original.Reserved, quantity, out var result, out _) ? result : null;
            case Mode.D: return Edit(original, quantity);
            default: throw new ArgumentException();
        }
    }
}
