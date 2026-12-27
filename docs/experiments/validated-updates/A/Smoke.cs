using Factories;
using Immutive.Invariants;

[assembly: System.Reflection.AssemblyMetadata("P4a.Update", "P4a.Optional")]

namespace P4a;

[GenerateInvariantFactory]
internal sealed partial class Optional
{
    public DeliveryWindow? Child { get; }
    public int With { get; }
    public int TryWith { get; }

    [Invariant(nameof(With), nameof(TryWith))]
    private static bool Order(int first, int second) => first <= second;
}

internal static class Smoke
{
    public static void Main()
    {
        OptionA.Verify();
        var empty = Optional.Create(null, 1, 2);
        var edit = new OptionalUpdate().ChangeChild(new DeliveryWindowUpdate().WithStart(4));
        var child = DeliveryWindow.Create(2, 5);
        var add = new OptionalUpdate().WithChild(child).Then(edit);
        if (edit.TryApply(empty, out var error, out _) != null || error != "Child.MissingChild" ||
            add.TryApply(empty, out _, out _) is not { Child: { Start: 4, End: 5 } } result ||
            edit.WithChild(null).TryApply(result, out _, out _) is not { Child: null } ||
            add.WithWith(3).WithTryWith(4).TryApply(empty, out _, out _) is not { With: 3, TryWith: 4 } ||
            add.WithWith(3).TryApply(empty, out error, out _) != null || error != "Order" ||
            empty.Child != null || child.Start != 2)
            throw new InvalidOperationException("Optional child, replacement or collision");
        Console.WriteLine("A passed");
    }
}
