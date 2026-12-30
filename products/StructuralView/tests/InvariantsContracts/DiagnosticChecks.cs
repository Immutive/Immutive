using __InvariantFailures = System.Int32;
using System.Collections;
using System.ComponentModel.DataAnnotations;
using Immutive.Invariants;

internal static class DiagnosticChecks
{
    internal static void Run()
    {
        static IReadOnlyList<Violation> Reject(int left, int right)
        {
            if (Limits.TryCreate(left, right, out var value, out var errors) || value != null)
                throw new Exception("An invalid model escaped the factory");
            return errors;
        }

        // A read-only facade alone is insufficient when ICollection.SyncRoot
        // exposes its backing array. A caller could then change later diagnostics.
        static void Protected<T>(IReadOnlyList<T> list)
        {
#if !INVARIANTS_1_0
            if (list is ICollection { SyncRoot: IList { IsReadOnly: false } })
                throw new Exception("A shared diagnostic exposes mutable storage");
#endif
            if (list is not IList<T> writable) return;
            try { writable[0] = default!; throw new Exception("Mutation succeeded"); }
            catch (NotSupportedException) { }
        }

        var first = Reject(0, 1);
#if INVARIANTS_1_0
        // The released generator creates fresh wrappers. Their backing storage must stay local to one call.
        var repeated = Reject(0, 1);
        if (ReferenceEquals(((ICollection)first).SyncRoot, ((ICollection)repeated).SyncRoot) ||
            ReferenceEquals(((ICollection)first[0].Members).SyncRoot, ((ICollection)repeated[0].Members).SyncRoot))
            throw new Exception("The 1.0.0 generator shared mutable diagnostic storage across calls.");
#endif
        Protected(first);
        Protected(first[0].Members);
        var pair = Reject(3, 2);
        Protected(pair[0].Members);
        if (pair is not [{ Code: "Order", Members: ["Left", "Right"] }] ||
            Reject(0, 0) is not [{ Code: "RangeAttribute", Members: ["Left"] },
                                  { Code: "RangeAttribute", Members: ["Right"] }] ||
            Reject(5, 0) is not [{ Members: ["Left"] }, { Members: ["Right"] }, { Code: "Order" }] ||
            !Limits.TryCreate(2, 2, out var good, out var none) || good.Left != 2 || none.Count != 0 ||
            first is not [{ Code: "RangeAttribute", Members: ["Left"] }])
            throw new Exception("Rule order, correction, or retained diagnostic changed");
        Parallel.For(0, 128, i =>
        {
            var failure = i % 2 == 0 ? Reject(0, 2) : Reject(3, 2);
            if (failure.Count != 1 || failure[0].Code != (i % 2 == 0 ? "RangeAttribute" : "Order"))
                throw new Exception("Concurrent evaluations exchanged failures");
        });
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1024; ++i) Reject(3, 2);
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        Console.WriteLine($"Single invariant failure: {bytes} B for 1024 checks");
    }
}

[GenerateInvariantFactory]
internal sealed partial record Limits
{
    [Range(1, 4)] public __InvariantFailures Left { get; }
    [Range(1, 4)] public int Right { get; }

    [Invariant(nameof(Left), nameof(Right))]
    private static bool Order(int left, int right) => left <= right;
}
