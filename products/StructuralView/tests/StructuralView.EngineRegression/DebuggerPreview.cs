using System.Diagnostics;
using System.Reflection;
using Immutive.StructuralView.Engine;

internal static class DebuggerPreview
{
    private sealed class Payload
    {
        public override string ToString() => throw new InvalidOperationException("業務データの文字列化");
        public override int GetHashCode() => throw new InvalidOperationException("業務データのハッシュ");
        public override bool Equals(object? other) => throw new InvalidOperationException("業務データの比較");
    }

    internal static void Run()
    {
        var key = PathSegment.Key.Create(new Payload());
        var path = StructurePath.Root.Append(new PathSegment.Member("Hidden"));
        for (int i = 0; i < 8; i++) path = path.Append(new PathSegment.Index(i));
        path = path.Append(key);
        Check.True(Preview(path).EndsWith("[7][<Payload>]", StringComparison.Ordinal));
        Check.False(Preview(path).Contains("Hidden", StringComparison.Ordinal));
        Check.Equal("[<Payload>]", Preview(key));
        Check.True(Preview(StructureNode.Scalar.FromMapKey(key)).Contains("<Payload>", StringComparison.Ordinal));
        var text = Preview(StructureNode.Scalar.Create(PathSegment.Root.Instance, "A\nB" + new string('x', 256)));
        Check.True(text.Contains("A\\nB", StringComparison.Ordinal) && !text.Contains('\n') && text.Length < 100);

        int inspections = 0, reads = 0;
        var amount = new PathSegment.Member("Amount",
            label: _ => throw new InvalidOperationException("項目名の翻訳"));
        StructureNode Inspect(int value)
        {
            inspections++;
            return StructureNode.Group.DeferredObject(PathSegment.Root.Instance, [amount], _ =>
            {
                reads++;
                return new StructureNode.Scalar(amount, value, InspectionEquality<int>.Default,
                    formatter: (_, _) => throw new InvalidOperationException("金額の書式化"));
            }, typeof(Payload));
        }

        var comparison = new Comparison(() => Inspect(1), () => Inspect(2), false);
        Check.True(Preview(comparison).Contains("<deferred>", StringComparison.Ordinal));
        Check.Equal(0, inspections);
        Check.True(Preview(comparison.Before).Contains("Count = 1", StringComparison.Ordinal));
        Check.Equal(1, inspections);
        Check.Equal(0, reads);

        var change = comparison.Changes.Single();
        Check.True(Preview(comparison).Contains("Changes = 1", StringComparison.Ordinal));
        Check.True(Preview(change).Contains("$.Amount", StringComparison.Ordinal));
        var projected = comparison.Project();
        var row = projected.EnumerateRows().Single(r => r.After?.DirectChange is not null);
        Check.True(Preview(projected).Contains("Changes = 1", StringComparison.Ordinal));
        foreach (var item in new object[] { row, row.After!, row.After!.Source })
            Check.True(Preview(item).Contains("$.Amount", StringComparison.Ordinal));
        Check.Equal(2, inspections);
        Check.Equal(2, reads);
    }

    // デバッガが参照する属性と非公開プロパティを実際にたどる。
    private static string Preview(object value)
    {
        var type = value.GetType();
        Check.Equal("{DebuggerText,nq}", type.GetCustomAttribute<DebuggerDisplayAttribute>()?.Value);
        var property = type.GetProperty("DebuggerText", BindingFlags.NonPublic | BindingFlags.Instance);
        return Check.Is<string>(property?.GetValue(value));
    }
}
