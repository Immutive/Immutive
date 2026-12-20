using Immutive.Invariants;
using Immutive.StructuralView;

[GenerateInvariantFactory, GenerateStructureSchema("range"), GenerateStructureEdits]
internal sealed partial class GuardedRange
{
    public int Min { get; }
    public int Max { get; }

    [Invariant(nameof(Min), nameof(Max))]
    private static bool Ordered(int min, int max) => min <= max;

    internal static void Check()
    {
        if (TryCreate(2, 1, out var invalid, out var violations) || invalid != null ||
            violations is not [{ Code: "Ordered", Members: ["Min", "Max"] }])
            throw new InvalidOperationException("Unexpected factory result after trimming.");

        var edit = GuardedRange.StructureSchema.BeginEdit(Create(1, 2));
        edit.Fields.Min.Set(3);
        if (edit.Validation?.Issues is not [{ Code: "Ordered", Paths: [_, _] }] ||
            edit.TryBuild(out _, out var error) || error is not InvariantException)
            throw new InvalidOperationException("Lost a draft rule after trimming.");
        edit.Fields.Max.Set(4);
        if (!edit.TryBuild(out var valid, out _) || valid is not { Min: 3, Max: 4 })
            throw new InvalidOperationException("Failed to rebuild the corrected range.");
    }
}
