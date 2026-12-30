using System.Collections;
using System.ComponentModel.DataAnnotations;
using Immutive.Invariants;

internal static class MultipleFailures
{
    internal static void Run()
    {
        static IReadOnlyList<Violation> Reject(int mask)
        {
            if (FiveLimits.TryCreate(mask & 1, mask & 2, mask & 4, mask & 8, mask & 16,
                out var value, out var failures) || value != null)
                throw new Exception("A nonzero input must violate at least one range");
            return failures;
        }

        if (SingleLimit.TryCreate(-1, out var invalid, out var single) || invalid != null ||
            single is not [{ Code: "RangeAttribute", Members: ["First"] }] ||
            !SingleLimit.TryCreate(0, out var valid, out var none) || valid.First != 0 || none.Count != 0)
            throw new Exception("A model with only one check must preserve the factory contract");

        // Retain every combination, including equally sized results with different members.
        var saved = Enumerable.Range(1, 31).Select(Reject).ToArray();
        try
        {
            FiveLimits.TryCreate(-1, 1, 1, 1, 1, out _, out _);
            throw new Exception("Five failures must not suppress a later rule exception");
        }
        catch (FormatException error) when (error.Message == "first rule") { }

        Parallel.For(1, 32, mask =>
        {
            var previous = saved[mask - 1];
            var current = Reject(mask);
            if (previous is ICollection { SyncRoot: IList { IsReadOnly: false } storage } &&
                current is ICollection other && ReferenceEquals(storage, other.SyncRoot))
                throw new Exception("Two calls shared writable diagnostic storage");
            var expected = "ABCDE".Where((_, i) => (mask & (1 << i)) != 0).Select(c => c.ToString());
            foreach (var failures in new[] { previous, current })
                if (failures is IList<Violation> { IsReadOnly: false } ||
                    failures.Any(v => v.Code != "RangeAttribute") ||
                    !failures.Select(v => v.Members.Single()).SequenceEqual(expected))
                    throw new Exception($"Range failures changed for mask {mask}");
        });
    }
}

[GenerateInvariantFactory]
internal sealed partial record SingleLimit
{
    [Range(0, 1)] public int First { get; }
}

[GenerateInvariantFactory]
internal sealed partial record FiveLimits
{
    [Range(0, 0)] public int A { get; }
    [Range(0, 0)] public int B { get; }
    [Range(0, 0)] public int C { get; }
    [Range(0, 0)] public int D { get; }
    [Range(0, 0)] public int E { get; }

    [Invariant(nameof(A))]
    private static bool First(int a) => a == -1 ? throw new FormatException("first rule") : true;

    [Invariant(nameof(A))]
    private static bool Next(int a) => a == -1 ? throw new InvalidOperationException("later rule") : true;
}
