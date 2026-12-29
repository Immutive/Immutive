using Immutive.Invariants;

namespace Probe;

// Criterion selected after the first run, before trying the revised tool.
// One reserved serial number is identified by its batch and slot.
[GenerateInvariantFactory]
public sealed partial class Batch
{
    public int Serial { get; }

    [Invariant(nameof(Serial))]
#if AFTER
    static bool Available(int n) => n / 17 != 32841 || n % 17 != 13;
#else
    static bool Available(int n) => true;
#endif
}
