using System.Collections.Immutable;

// Ordinary caller. A missing interceptor still leaves a working program.
internal static class Cart
{
    public static int Count(ImmutableList<Line> lines) => Rules.CountDirect(lines);
    public static bool Any(ImmutableList<Line> lines) => Rules.AnyDirect(lines);
    public static int Sum(ImmutableList<Line> lines) => Rules.SumDirect(lines);
    public static int External(ImmutableList<Line> lines) => Rules.External(lines);
    public static ImmutableList<Line> Edit(ImmutableList<Line> lines, int i, Line value) => lines.SetItem(i, value);
}
