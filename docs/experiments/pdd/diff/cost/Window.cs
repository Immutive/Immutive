using System.ComponentModel.DataAnnotations;
using Immutive.Invariants;

namespace Delivery;

[GenerateInvariantFactory]
public sealed partial class Window
{
    [Range(0, 60)]
    public int Start { get; }
    [Range(0, 60)]
    public int End { get; }

    [Invariant(nameof(Start), nameof(End), Code = "Order")]
    private static bool Ordered(int start, int end) => start <= end;
}
