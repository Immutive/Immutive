using System.ComponentModel.DataAnnotations;
using Immutive.Invariants;
using Immutive.Updates;
using static Shop.Program;

namespace Shop;

// The revision and 64 cells span two mask words. Row H has targets in both.
[GenerateInvariantFactory]
internal sealed partial class BoardRow
{
    [Range(0, 10)] public int C1 { get; }
    [Range(0, 10)] public int C2 { get; }
    [Range(0, 10)] public int C3 { get; }
    [Range(0, 10)] public int C4 { get; }
    [Range(0, 10)] public int C5 { get; }
    [Range(0, 10)] public int C6 { get; }
    [Range(0, 10)] public int C7 { get; }
    [Range(0, 10)] public int C8 { get; }
}

[GenerateInvariantFactory]
internal sealed partial class Board
{
    public BoardRow A { get; }
    public BoardRow B { get; }
    public BoardRow C { get; }
    public BoardRow D { get; }
    public BoardRow E { get; }
    public BoardRow F { get; }
    public BoardRow G { get; }
    public BoardRow H { get; }
    [Range(0, 100)] public int Revision { get; }
}

internal partial struct Wide
{
    [GenerateUpdates]
    public static (
        int Revision,
        int A1, int A2, int A3, int A4, int A5, int A6, int A7, int A8,
        int B1, int B2, int B3, int B4, int B5, int B6, int B7, int B8,
        int C1, int C2, int C3, int C4, int C5, int C6, int C7, int C8,
        int D1, int D2, int D3, int D4, int D5, int D6, int D7, int D8,
        int E1, int E2, int E3, int E4, int E5, int E6, int E7, int E8,
        int F1, int F2, int F3, int F4, int F5, int F6, int F7, int F8,
        int G1, int G2, int G3, int G4, int G5, int G6, int G7, int G8,
        int H1, int H2, int H3, int H4, int H5, int H6, int H7, int H8) Read(Board b) => (
        b.Revision,
        b.A.C1, b.A.C2, b.A.C3, b.A.C4, b.A.C5, b.A.C6, b.A.C7, b.A.C8,
        b.B.C1, b.B.C2, b.B.C3, b.B.C4, b.B.C5, b.B.C6, b.B.C7, b.B.C8,
        b.C.C1, b.C.C2, b.C.C3, b.C.C4, b.C.C5, b.C.C6, b.C.C7, b.C.C8,
        b.D.C1, b.D.C2, b.D.C3, b.D.C4, b.D.C5, b.D.C6, b.D.C7, b.D.C8,
        b.E.C1, b.E.C2, b.E.C3, b.E.C4, b.E.C5, b.E.C6, b.E.C7, b.E.C8,
        b.F.C1, b.F.C2, b.F.C3, b.F.C4, b.F.C5, b.F.C6, b.F.C7, b.F.C8,
        b.G.C1, b.G.C2, b.G.C3, b.G.C4, b.G.C5, b.G.C6, b.G.C7, b.G.C8,
        b.H.C1, b.H.C2, b.H.C3, b.H.C4, b.H.C5, b.H.C6, b.H.C7, b.H.C8);

    public static void CheckWordBoundary()
    {
        var row = BoardRow.Create(0, 0, 0, 0, 0, 0, 0, 0);
        var original = Board.Create(row, row, row, row, row, row, row, row, 1);
        Wide changes = default;
        changes.SetRevision(2);
        Check(changes.HasRevision && !changes.HasA1 && !changes.HasH8);
        changes.SetA1(1);
        changes.SetH7(7);
        changes.SetH8(8);
        Check(changes.TryApply(original, out var result, out _));
        Check(result.A.C1 == 1 && result.H.C7 == 7 && result.H.C8 == 8 && result.Revision == 2);
        Check(result.A.C8 == 0 && result.H.C1 == 0 && ReferenceEquals(row, result.B));
        changes.ClearA1();
        changes.ClearH7();
        changes.ClearRevision();
        Check(!changes.IsEmpty && changes.HasH8);
        Check(changes.TryApply(original, out var onlyH8, out _));
        Check(ReferenceEquals(onlyH8.A, row) && onlyH8.Revision == 1 && onlyH8.H.C7 == 0 && onlyH8.H.C8 == 8);
        changes.ClearH8();
        Check(changes.IsEmpty);
    }
}
