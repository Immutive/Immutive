// Input: Stop after this many bins | 集計を止める箱数
// Try: Bins 1 to 100 each gain their bin number in units. Total just the first N values and changes. | 箱 1〜100 に箱番号と同じ個数を入れます。先頭の指定数だけ値と変更を集計します。
using Immutive.StructuralView;

namespace Scenarios.Case04;

[GenerateStructureSchema("bins")]
internal sealed record Bins(int[] Units);

public static class Example
{
    private sealed class Tally(int limit) : IStructureValueVisitor, IStructureChangeVisitor
    {
        public int Count { get; private set; }
        public int Sum { get; private set; }

        public bool Value<T>(in StructureVisitPath path, T value)
        {
            if (value is not int units) throw new InvalidOperationException("Expected a bin count.");
            Sum += units;
            // Returning false ends this traversal immediately.
            // false を返した時点で今回の走査を終える。
            return ++Count < limit;
        }

        public bool Modified<T>(in StructureVisitPath path, T before, T after) => Value(path, after);
        public bool Structural(StructureChange change) => throw new InvalidOperationException("Expected fixed bins.");
    }

    public static string Run(int input)
    {
        var empty = new Bins(new int[100]);
        var filled = new Bins(Enumerable.Range(1, 100).ToArray());
        var values = new Tally(input);
        var changes = new Tally(input);
        bool readAll = Bins.StructureSchema.VisitValues(filled, values);
        bool comparedAll = Bins.StructureSchema.VisitChanges(empty, filled, changes);
        if (readAll || comparedAll || values.Count != input || changes.Count != input ||
            values.Sum != input * (input + 1) / 2 || changes.Sum != values.Sum)
            throw new InvalidOperationException("The traversal did not stop at the requested bin.");
        return $"Values = {values.Count}/100   Changes = {changes.Count}/100   Units = {values.Sum}";
    }
}
