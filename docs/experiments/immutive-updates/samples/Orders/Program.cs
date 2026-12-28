using System.Collections.Immutable;
using System.ComponentModel.DataAnnotations;
using Immutive.Invariants;
using Immutive.Updates;

namespace Orders;

[GenerateInvariantFactory]
public sealed partial class Quantity
{
    [Range(1, 100)] public int Units { get; }
    [Range(1, 100)] public int Available { get; }

    [Invariant(nameof(Units), nameof(Available))]
    private static bool InStock(int units, int available) => units <= available;
}

[GenerateInvariantFactory]
public sealed partial class Line
{
    [Range(1, int.MaxValue)] public int Id { get; }
    public Quantity Quantity { get; }
    public string? Note { get; }
}

public partial struct LineChanges
{
    [GenerateUpdates]
    public static (int Units, string? Note) Read(Line row)
        => (row.Quantity.Units, row.Note);
}

internal struct UnitsTotal(long value) : IChangeFold<Line, LineChanges>
{
    public long Value = value;

    public void Add(Line original, LineChanges edit)
    {
        if (edit.HasUnits)
            Value += (long)edit.GetUnits(original) - original.Quantity.Units;
    }
}

internal static class Program
{
    public static void Main()
    {
        ImmutableArray<Line> lines = [
            Line.Create(10, Quantity.Create(2, 8), "Deliver on Friday"),
            Line.Create(20, Quantity.Create(4, 9), null),
            Line.Create(30, Quantity.Create(1, 5), null)
        ];
        var total = new UnitsTotal(lines.Sum(line => (long)line.Quantity.Units));
        var edits = new UpdateBatch<int, Line, LineChanges>(line => line.Id);
        edits.SetUnits(10, 9);
        edits.SetNote(10, null);
        edits.SetUnits(20, 3);

        if (edits.TryApply(lines, out var rejected, out var issues) || rejected != lines)
            throw new InvalidOperationException("An invalid row must reject the whole batch.");
        foreach (var issue in issues)
            if (issue.Failure is { } error)
                foreach (var v in error.Violations)
                    Console.WriteLine($"{issue.Key} {error.Path} {v.Code}");

        edits.SetUnits(10, 5);
        if (!edits.TryFold(lines, total, out var nextTotal) ||
            !edits.TryApply(lines, out var candidate, out _))
            throw new InvalidOperationException("The corrected rows should be valid.");

        // Aggregate checks use the complete candidate. Publish only on success.
        if (nextTotal.Value > 10)
            throw new InvalidOperationException("Order limit exceeded.");
        if (candidate[0].Note != null || candidate[0].Quantity.Units != 5 ||
            candidate[1].Quantity.Units != 3 || !ReferenceEquals(lines[2], candidate[2]) ||
            lines[0].Quantity.Units != 2 || nextTotal.Value != candidate.Sum(x => x.Quantity.Units))
            throw new InvalidOperationException("Unexpected change or loss of sharing.");
        lines = candidate;
        total = nextTotal;
        edits.Clear();
        Console.WriteLine($"Committed {total.Value} units");
    }
}
