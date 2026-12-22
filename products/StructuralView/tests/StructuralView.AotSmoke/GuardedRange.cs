using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Immutive.Invariants;
using Immutive.StructuralView;
using StructuralView.AotSmoke;

[GenerateInvariantFactory(ResourceType = typeof(GuardedText)), GenerateStructureSchema("range"), GenerateStructureEdits]
internal sealed partial class GuardedRange
{
    [Range(0, 100)]
    public int Min { get; }
    public int Max { get; }

    [Invariant(nameof(Min), nameof(Max))]
    private static bool Ordered(int min, int max) => min <= max;

    internal static void Check()
    {
        if (TryCreate(101, 2, out var invalid, out var violations) || invalid != null ||
            violations is not [{ Code: "RangeAttribute", Members: ["Min"] }, { Code: "Ordered", Members: ["Min", "Max"] }])
            throw new InvalidOperationException("Unexpected factory result after trimming.");

        var edit = GuardedRange.StructureSchema.BeginEdit(Create(1, 2));
        edit.Fields.Min.Set(101);
        if (edit.Validation?.Issues is not
            [{ Code: "RangeAttribute", Paths: [_] } limit, { Code: "Ordered", Paths: [_, _] } order] ||
            edit.TryBuild(out _, out var error) || error is not InvariantException)
            throw new InvalidOperationException("Lost a draft rule after trimming.");
        foreach (var (culture, bounds, sequence) in new[]
        {
            ("ja-JP", "下限は0～100です。", "下限は上限以下にしてください。"),
            ("en-US", "Minimum must be between 0 and 100.", "Minimum must not exceed maximum.")
        })
        {
            var language = CultureInfo.GetCultureInfo(culture);
            if (violations[0].GetMessage(language) != bounds || limit.GetMessage(language) != bounds ||
                violations[1].GetMessage(language) != sequence || order.GetMessage(language) != sequence)
                throw new InvalidOperationException($"Lost factory or draft translations for {culture} after trimming.");
        }
        edit.Fields.Min.Set(3);
        if (edit.Validation?.Issues is not [{ Code: "Ordered", Paths: [_, _] }])
            throw new InvalidOperationException("Correcting the lower bound should leave only the ordering fault.");
        edit.Fields.Max.Set(4);
        if (!edit.TryBuild(out var valid, out _) || valid is not { Min: 3, Max: 4 })
            throw new InvalidOperationException("Failed to rebuild the corrected range.");
    }
}

namespace StructuralView.AotSmoke
{
    internal sealed class GuardedText;
}
