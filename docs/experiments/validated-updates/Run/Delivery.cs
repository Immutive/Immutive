using Factories;
using Immutive.Invariants;
using Immutive.StructuralView;
using Immutive.StructuralView.Editing;

namespace P4a;

[GenerateStructureSchema("delivery"), GenerateStructureEdits]
public sealed record Envelope(DeliveryPlan Plan);

internal static class Delivery
{
    internal static DeliveryPlan? Move(Mode mode, DeliveryPlan original, int start, int end, int deadline, out string? error)
    {
        switch (mode)
        {
            case Mode.A: return OptionA.Move(original, start, end, deadline, out error);
            case Mode.B: return OptionB.Move(original, start, end, deadline, out error);
            case Mode.C: return Manual(original, start, end, deadline, out error);
            case Mode.D: return Editing(original, start, end, deadline, out error);
            default: throw new ArgumentOutOfRangeException(nameof(mode));
        }
    }

    internal static DeliveryPlan? Manual(DeliveryPlan original, int start, int end, int deadline, out string? error)
    {
        if (!DeliveryWindow.TryCreate(start, end, out var window, out var violations))
        {
            error = "Window." + violations[0].Code;
            return null;
        }
        error = DeliveryPlan.TryCreate(original.Shipment, window, deadline, out var plan, out violations)
            ? null : violations[0].Code;
        return plan;
    }

    internal static DeliveryPlan? Editing(DeliveryPlan original, int start, int end, int deadline, out string? error)
    {
        var editor = Envelope.StructureSchema.BeginEdit(new(original), validation: false);
        editor.Batch(f =>
        {
            f.Plan.Window.Start.Set(start);
            f.Plan.Window.End.Set(end);
            f.Plan.Deadline.Set(deadline);
        });
        if (!editor.TryBuild(out var result, out var failure))
        {
            if (failure is not InvariantException rejected) throw failure!;
            var code = rejected.Violations[0].Code;
            error = code == "WithinDeadline" ? code : "Window." + code;
            return null;
        }
        error = null;
        return result.Plan;
    }
}
