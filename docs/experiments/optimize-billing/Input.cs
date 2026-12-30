#if RULES
using System.ComponentModel.DataAnnotations;
using Immutive.Invariants;
#endif
#if EDIT
using Immutive.StructuralView;
#endif

internal static class Input
{
#if EDIT
    private static readonly MeterDraft Initial = new(0);
#endif

    internal static bool Try(int requested, out int units)
    {
        units = 0;
#if EDIT
        // Each request starts a new draft. Building it does not certify the range.
        var edit = MeterDraft.StructureSchema.BeginEdit(Initial);
        edit.Fields.Units.Set(requested);
        if (!edit.TryBuild(out var draft, out _)) return false;
        requested = draft.Units;
#endif
#if RULES
        if (!MeterValue.TryCreate(requested, out var reading, out _)) return false;
        units = reading.Units;
#else
        if (requested is < 0 or > 9999) return false;
        units = requested;
#endif
        return true;
    }
}

#if EDIT
[GenerateStructureSchema("meter"), GenerateStructureEdits]
public sealed record MeterDraft(int Units);
#endif

#if RULES
[GenerateInvariantFactory]
public sealed partial record MeterValue
{
    [Range(0, 9999)] public int Units { get; }
}
#endif
