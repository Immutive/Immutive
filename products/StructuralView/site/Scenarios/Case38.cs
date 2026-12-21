// Input: First quantity | 先頭の数量
// Try: Set the first quantity. Compare all value and change notifications with the first notification from each traversal. | 配列の先頭の数量を変えます。値と差分の全件通知を、それぞれ最初の通知で止めた結果と比べます。
using Immutive.StructuralView;

namespace Scenarios.Case38;

[GenerateStructureSchema("stock")]
internal sealed record Stock(int[] Quantities);

public static class Example
{
    public static string Run(int input)
    {
        var schema = Stock.StructureSchema;
        var before = new Stock([0, 4, 6]);
        var after = new Stock([input, 4, 8]);

        string Visit(int limit)
        {
            var values = new Log(limit);
            var changes = new Log(limit);
            // A stopped walk leaves open groups. Only commit totals for a completed traversal.
            // 途中で停止すると未完了のグループが残る。全件の処理を終えた場合だけ合計を確定する。
            bool completed = schema.VisitValues(after, values);
            if (values.Opened == 0 || completed != (values.Opened == values.Closed))
                throw new InvalidOperationException("Check unfinished groups before committing totals.");
            schema.VisitChanges(before, after, changes);
            return $"Values   {string.Join(", ", values.Rows)}\nChanges  {string.Join(", ", changes.Rows)}";
        }
        return $"All\n{Visit(int.MaxValue)}\nFirst only\n{Visit(1)}";
    }

    private sealed class Log(int limit) : IStructureValueVisitor, IStructureChangeVisitor
    {
        public List<string> Rows { get; } = [];

        public int Opened { get; private set; }
        public int Closed { get; private set; }
        public bool Enter(in StructureVisitPath path, StructureGroupKind kind) { Opened++; return true; }
        public bool Leave(in StructureVisitPath path, StructureGroupKind kind) { Closed++; return true; }

        private bool Add(string row)
        {
            Rows.Add(row);
            return Rows.Count < limit;
        }

        public bool Value<T>(in StructureVisitPath path, T value) => Add($"{path.ToPath()} = {value}");
        public bool Modified<T>(in StructureVisitPath path, T before, T after) =>
            Add($"{path.ToPath()} {before} → {after}");
        public bool Structural(StructureChange change) => Add($"{change.Path} {change.Kind}");
    }
}
