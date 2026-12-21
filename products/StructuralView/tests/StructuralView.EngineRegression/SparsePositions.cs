using Immutive.StructuralView.Engine;

internal static class SparsePositions
{
    // Construct sparse nodes directly so each side may omit any subset
    // independently of the public "match either side" selection rule.
    internal static void Check()
    {
        var reference = Environment.GetEnvironmentVariable("SV_ORACLE_DIR") is { } dir
            ? File.ReadLines(Path.Combine(dir, "match.txt")).Select(line => line.Split('|'))
                .ToDictionary(v => (v[1], v[2]), v => v[3])
            : null;
        const int width = 4;
        var subsets = Enumerable.Range(0, 1 << width)
            .Select(mask => Enumerable.Range(0, width).Where(k => (mask & 1 << k) != 0).ToArray()).ToArray();

        foreach (var before in subsets)
        foreach (var after in subsets)
        {
            var result = Select(before, 10).CompareStructure(Select(after, 20));
            var indices = before.Union(after).Order().ToArray();
            var changes = result.Changes.ToArray();
            if (result.HasChanges != (indices.Length > 0) || changes.Length != indices.Length)
                throw new InvalidOperationException("選択した位置と差分の数が一致しません。");

            var codes = "0000".ToCharArray();
            foreach (var (index, change) in indices.Zip(changes))
            {
                (object? Old, object? New, char Code) actual = change switch
                {
                    Change.Removed r when r.BeforeIndex == index => (Value(r.Before), null, '1'),
                    Change.Modified m => (Value(m.Before), Value(m.After), '2'),
                    Change.Added a when a.AfterIndex == index => (null, Value(a.After), '3'),
                    _ => throw new InvalidOperationException("位置または差分の種類が不正です。")
                };
                int? old = before.Contains(index) ? index + 10 : null;
                int? current = after.Contains(index) ? index + 20 : null;
                if (change.Path.LastSegment is not PathSegment.Index pos || pos.Position != index ||
                    !Equals(old, actual.Old) || !Equals(current, actual.New))
                    throw new InvalidOperationException($"位置 {index} の値または位置が一致しません。");
                codes[index] = actual.Code;
            }

            // Two overlapping windows of length three cover all four positions.
            if (reference is null) continue;
            for (int start = 0; start <= width - 3; start++)
            {
                string Keys(int[] side) => string.Concat(side.Where(k => k >= start && k < start + 3).Select(k => k - start));
                if (reference[(Keys(before), Keys(after))] != new string(codes, start, 3))
                    throw new InvalidOperationException("選択した位置の照合が参照モデルと異なります。");
            }
        }

        static object? Value(StructureNode node) => ((StructureNode.Scalar)node).Value;
        static StructureNode.Group Select(int[] indices, int offset)
        {
            var all = StructureNode.Group.DeferredSequence(PathSegment.Root.Instance, width,
                i => StructureNode.Scalar.Create(new PathSegment.Index(i), offset + i), typeof(int[]));
            return all.SelectElements(indices, i => all.Children[i]);
        }
    }
}
