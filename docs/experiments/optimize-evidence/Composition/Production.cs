using System.ComponentModel.DataAnnotations;
using System.Linq;
using Immutive.Immutability;
using Immutive.Invariants;
using Immutive.Purity;
using Immutive.StructuralView;
using Rows = Immutive.ValueCollections.ValueList<Batch>;

// A small production scheduling fixture. Larger lots incur a quadratic penalty.
[Immutable, GenerateInvariantFactory, GenerateStructureSchema("batch"), GenerateStructureEdits]
public sealed partial record Batch
{
    [Range(0, 60000)] public int Units { get; }
    [Range(1, 200)] public int Station { get; }
}

public static class Schedule
{
    [Pure]
    public static long Penalty(int count) => (long)count * count;

    public static long Total(Rows rows) => rows.Sum(row => Penalty(row.Units));

    public static Rows Replace(Rows rows, int index, Batch next) => rows.SetItem(index, next);
}
