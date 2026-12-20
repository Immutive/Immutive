using Immutive.Invariants;
#if INTEGRATED
using Immutive.StructuralView;
[GenerateStructureSchema("window"), GenerateStructureEdits]
#endif
[GenerateInvariantFactory]
public sealed partial class DeliveryWindow
{
    public int Start { get; }
    public int End { get; }

    [Invariant(nameof(Start), nameof(End), Code = "InvalidRange")]
    private static bool Ordered(int start, int end) => start < end;

    [Invariant(nameof(Start))]
    private static bool NonNegative(int start) => start >= 0;
}
