using Immutive.StructuralView;

internal static class KeyedAmounts
{
    private sealed record Invoice(Line[] Lines);
    private sealed record Line(int Id, int Quantity, int UnitPrice);

    internal static void Measure()
    {
        var line = StructureSchema.Define<Line>("line",
            b => b.Scalar("Total", x => x.Quantity * x.UnitPrice));
        var schema = StructureSchema.Define<Invoice>("invoice",
            b => b.Repeat("Lines", x => x.Lines, x => x.Id, line));

        Console.WriteLine("# 金額を照合し、明細 ID と新旧値を一覧化。準備後の 7 標本の中央値");
        Console.WriteLine("method\tcount\titerations\tmedian_us\tB/op");
        foreach (int size in new[] { 128, 1024, 4096 })
        foreach (string pattern in new[] { "consecutive", "gaps", "irregular", "unsorted", "reverse" })
        {
            int Key(int i) => pattern switch
            {
                "consecutive" => 10001 + i,
                "irregular" => 10001 + i + i / 5 + i / 11,
                "unsorted" => 10001 + (i ^ 1) * 3,
                _ => 10001 + i * 3
            };
            var before = new Invoice([.. Enumerable.Range(0, size).Select(i => new Line(Key(i), 2, 20 + i))]);
            var after = new Invoice([.. before.Lines.Select((x, i) =>
                new Line(x.Id, 1, 40 + i * 2 + (i == size - 1 ? 1 : 0)))]);
            if (pattern == "reverse") Array.Reverse(after.Lines);

            List<(int Id, int Before, int After)> Read()
            {
                var changes = new List<(int, int, int)>();
                foreach (var change in schema.Compare(before, after).Changes)
                {
                    if (change.Kind == StructureChangeKind.Reordered) continue;
                    if (change is not { Kind: StructureChangeKind.Modified, Before.Value: int a, After.Value: int b }
                        || change.Path[1].Key is not int id || change.Path[2].MemberId != "Total")
                        throw new InvalidOperationException("金額以外の変更があります。");
                    changes.Add((id, a, b));
                }
                return changes;
            }

            int old = 40 + (size - 1) * 2;
            if (Read().Single() != (Key(size - 1), old, old + 1) ||
                schema.Compare(before, after).Changes.Count(c => c.Kind == StructureChangeKind.Reordered)
                    != (pattern == "reverse" ? 1 : 0))
                throw new InvalidOperationException($"{pattern} の変更した金額または順序が不正です。");
            // 逆順の 4,096 件でも一標本が 1〜2 回だけの実行にならないようにする。
            Measurements.Measure(pattern, size, () => Read().Count, targetMicroseconds: 20_000);
        }
    }
}
