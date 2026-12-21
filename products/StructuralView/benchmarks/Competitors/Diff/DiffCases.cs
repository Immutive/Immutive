using Immutive.StructuralView;
using KellermanSoftware.CompareNetObjects;
using Differ = ObjectDiff.ObjectDiffer;

namespace Competitors.Diff;

[GenerateStructureSchema("orders")]
public sealed record Order(Line[] Lines);

public sealed record Line(
    [property: StructureSchemaKey, SmartObjectDiffKit.DiffKey, Aqua.GraphCompare.ObjectKey] int Id, int Price);

internal static partial class DiffCases
{
    private static readonly CompareLogic Full = Comparer(int.MaxValue);
    private static readonly CompareLogic First = Comparer(1);
    private static readonly SmartObjectDiffKit.ObjectDiffer Smart = SmartObjectDiffKit.ObjectDiffer.Create().Build();
    private static readonly Aqua.GraphCompare.GraphComparer AquaComparer = new();
    private static readonly ObjectDiff.DiffOptions Options =
        new ObjectDiff.DiffOptions().MatchCollectionElementsByKey<Line>(line => line.Id);

    private static CompareLogic Comparer(int limit)
    {
        var logic = new CompareLogic();
        logic.Config.MaxDifferences = limit;
        logic.Config.IgnoreCollectionOrder = true;
        logic.Config.CollectionMatchingSpec.Add(typeof(Line), [nameof(Line.Id)]);
        return logic;
    }

    public static void Run()
    {
        Method[] methods =
        [
            Schema("StructuralView", Order.StructureSchema),
            Schema("Reflection", StructureSchema.From<Order>("orders")),
            Adapter("CompareNETObjects", (l, r) => Full.Compare(l, r),
                (l, r) => Full.Compare(l, r).Differences.Count(), (l, r) => !First.Compare(l, r).AreEqual,
                result => result.Differences.Select(d =>
                    Read("Modified", d.GetShortItem(), d.Object1Value, d.Object2Value))),
            Adapter("SmartObjectDiffKit", (l, r) => Smart.Compare(l, r),
                (l, r) => Smart.Compare(l, r).Differences.Count(), (l, r) => !Smart.Compare(l, r).IsEqual,
                result => result.Differences.Select(d =>
                    Read(d.DifferenceType.ToString(), d.PropertyPath, d.OldValue, d.NewValue))),
            Adapter("ObjectDiff.Net", (l, r) => Differ.Compare(l, r, Options),
                (l, r) => Differ.Compare(l, r, Options).Changes.Count(), (l, r) => !Differ.Compare(l, r, Options).AreEqual,
                result => result.Changes.Select(d =>
                    Read(d.Kind.ToString(), d.Path, d.OldValue, d.NewValue))),
            Adapter("aqua-graphcompare", (l, r) => AquaComparer.Compare(l, r),
                (l, r) => AquaComparer.Compare(l, r).Deltas.Count(), (l, r) => !AquaComparer.Compare(l, r).IsMatch,
                result => result.Deltas.Select(Read), limit: 128)
        ];
        Features(methods);
        foreach (int size in new[] { 128, 1024, 4096 })
        foreach (string scenario in new[] { "none", "first", "last", "sparse", "all" })
        {
            bool Change(int i) => scenario switch
            {
                "none" => false, "first" => i == 0, "last" => i == size - 1, "sparse" => i % 10 == 0, "all" => true,
                _ => throw new ArgumentOutOfRangeException(nameof(scenario))
            };
            // キーが価格や添字と重ならないようにする。変更なしの場合も左右は独立したオブジェクト。
            var positions = Enumerable.Range(0, size);
            var left = new Order(positions.Select(i => new Line(50000 + i, i + 1)).ToArray());
            var right = new Order(positions.Select(i => new Line(50000 + i, Change(i) ? -i - 1 : i + 1)).ToArray());
            var expected = positions.Where(Change).Select(i => new PriceChange(50000 + i, i + 1, -i - 1)).ToArray();

            foreach (var method in methods)
            {
                if (size > method.MaxSize)
                {
                    Skip("budget");
                    continue;
                }
                if (!Matches(method.Read(left, right), expected) || method.Count(left, right) != expected.Length ||
                    method.Any(left, right) != (expected.Length > 0))
                {
                    if (method.Name is "StructuralView" or "Reflection")
                        throw new InvalidOperationException($"{method.Name} {size} {scenario} の単価変更が一致しません。");
                    Skip("incompatible");
                    continue;
                }

                // 各ライブラリの結果をそのまま保持する。検査用の変換は計測に含めない。
                Bench.Measure("full", size, scenario, method.Name, () => method.Full(left, right));
                Bench.Measure("count", size, scenario, method.Name, () => method.Count(left, right));
                Bench.Measure("any", size, scenario, method.Name, () => method.Any(left, right));

                void Skip(string reason)
                {
                    foreach (string operation in new[] { "full", "count", "any" })
                        Bench.Skip(operation, size, scenario, method.Name, reason);
                }
            }
            MeasureVisitor(left, right, scenario, expected);
        }
    }

    private sealed record Method(string Name, Func<Order, Order, object> Full, Func<Order, Order, int> Count,
        Func<Order, Order, bool> Any, Func<Order, Order, IEnumerable<PriceChange>> Read, int MaxSize);

    // 計測する full で得た結果からキーと値を取り出す。検査と計測で実装を取り違えないようにする。
    private static Method Adapter<T>(string name, Func<Order, Order, T> full,
        Func<Order, Order, int> count, Func<Order, Order, bool> any,
        Func<T, IEnumerable<PriceChange>> prices, int limit = int.MaxValue) where T : class
        => new(name, full, count, any, (l, r) => prices(full(l, r)), limit);

    private static Method Schema(string name, StructureSchema<Order> schema) => Adapter(name,
        (l, r) => schema.Compare(l, r).Changes.ToArray(),
        (l, r) => schema.Compare(l, r).Changes.Count(), (l, r) => schema.Compare(l, r).HasChanges,
        changes => changes.Select(c => c.Kind == StructureChangeKind.Modified
            ? Read(c.Path, c.Before?.Value, c.After?.Value) : default));

    // 有効なキーはすべて正の数。default は単価の変更として解釈できない通知を表す。
    private readonly record struct PriceChange(int Id, int Before, int After);

    private static bool Matches(IEnumerable<PriceChange> actual, PriceChange[] expected)
        => actual.OrderBy(x => x.Id).SequenceEqual(expected);

    private static PriceChange Read(StructurePath path, object? before, object? after)
        => path.Count == 3 && path[0].MemberId == nameof(Order.Lines) && path[1].Key is int id &&
           path[2].MemberId == nameof(Line.Price) && before is int a && after is int b ? new(id, a, b) : default;

    private static PriceChange Read(string kind, string path, object? before, object? after)
    {
        // 比較製品により Lines[Id:50000].Price または Lines[50000].Price を返す。
        var key = System.Text.RegularExpressions.Regex.Match(path, @"^Lines\[(?:Id:)?([0-9]+)\]\.Price$");
        return kind == "Modified" && key.Success && int.TryParse(key.Groups[1].Value, out int id) &&
            int.TryParse(before?.ToString(), out int a) && int.TryParse(after?.ToString(), out int b)
            ? new(id, a, b) : default;
    }

    private static PriceChange Read(Aqua.GraphCompare.Delta d)
        => d.ChangeType == Aqua.GraphCompare.ChangeType.Update &&
           d.PropertyFrom?.Name == nameof(Line.Price) && d.PropertyTo?.Name == nameof(Line.Price) &&
           d.Breadcrumb.ItemFrom?.Instance is Line left && d.Breadcrumb.ItemTo?.Instance is Line right &&
           left.Id == right.Id && d.Old.Value is int a && d.New.Value is int b ? new(left.Id, a, b) : default;

    private static void MeasureVisitor(Order left, Order right, string scenario, PriceChange[] expected)
    {
        var schema = Order.StructureSchema;
        int Visit(bool stop, List<PriceChange>? trace = null)
        {
            var visitor = new Counter(stop, trace);
            bool completed = schema.VisitChanges(left, right, ref visitor);
            if (completed != (!stop || visitor.Count == 0)) throw new InvalidOperationException("停止状態が違います。");
            return visitor.Count;
        }
        var all = new List<PriceChange>();
        var first = new List<PriceChange>();
        if (Visit(false, all) != expected.Length || !all.SequenceEqual(expected) ||
            Visit(true, first) != Math.Min(1, expected.Length) || !first.SequenceEqual(expected.Take(1)))
            throw new InvalidOperationException("通知された単価の変更が一致しません。");
        Bench.Measure("count", left.Lines.Length, scenario, "VisitChanges", () => Visit(false));
        Bench.Measure("any", left.Lines.Length, scenario, "VisitChanges", () => Visit(true) != 0);
    }

    private struct Counter(bool stop, List<PriceChange>? trace) : IStructureChangeVisitor
    {
        public int Count;

        public bool Modified<T>(in StructureVisitPath path, T before, T after)
        {
            trace?.Add(Read(path.ToPath(), before, after));
            Count++;
            return !stop;
        }

        public bool Structural(StructureChange change) => throw new InvalidOperationException($"想定外の変更です。{change.Kind}");
    }
}
