[assembly: System.Reflection.AssemblyMetadata("P4a.Update", "ConfigurationEditor.Budget")]

namespace ConfigurationEditor;

// Isolate generation on the actual submodel. This is not a Settings publication path.
public static class PoolProbe
{
    public static Budget? Revise(Budget pool, int capacity, int allocated) =>
        new BudgetUpdate().WithCapacity(capacity).WithAllocated(allocated).TryApply(pool, out _, out _);
}
