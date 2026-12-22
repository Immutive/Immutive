using System.Diagnostics;
using Immutive.StructuralView;

[GenerateStructureSchema("batch")]
internal sealed record OrderBatch(OrderLine[] Lines);
internal sealed record OrderLine(int Id, double Price, double Weight);

internal static class ArrayVisitors
{
    private const int Size = 10_000;

    // 比較の左右は別インスタンス。位置で照合し、指定した明細の単価だけを 1 上げる。
    private static OrderBatch Input(Func<int, bool> changed) => new(Enumerable.Range(0, Size)
        .Select(i => new OrderLine(i, i + 0.5 + (changed(i) ? 1 : 0), 2 * i)).ToArray());

    private static StructureSchema<OrderBatch> Define()
    {
        var line = StructureSchema.Define<OrderLine>("line", b =>
        {
            b.Scalar(nameof(OrderLine.Id), x => x.Id);
            b.Scalar(nameof(OrderLine.Price), x => x.Price);
            b.Scalar(nameof(OrderLine.Weight), x => x.Weight);
        });
        return StructureSchema.Define<OrderBatch>("batch", b => b.Repeat(nameof(OrderBatch.Lines), x => x.Lines, line));
    }

    private struct Total(bool stop) : IStructureValueVisitor, IStructureChangeVisitor
    {
        internal int Count;
        internal double Sum;
        public bool Enter(in StructureVisitPath path, StructureGroupKind kind) => true;
        public bool Leave(in StructureVisitPath path, StructureGroupKind kind) => true;

        public bool Value<T>(in StructureVisitPath path, T value)
        {
            Count++;
            Sum += typeof(T) == typeof(int) ? (int)(object)value! : (double)(object)value!;
            return !stop;
        }

        public bool Modified<T>(in StructureVisitPath path, T before, T after)
        {
            Count++;
            Sum += (double)(object)after! - (double)(object)before!;
            return !stop;
        }

        public bool Structural(StructureChange change) => throw new InvalidOperationException($"想定外の変更です。{change.Kind}");
    }

    private static int Visit(StructureSchema<OrderBatch> schema, OrderBatch before, OrderBatch? after,
        bool stop, int count, double sum)
    {
        var total = new Total(stop);
        bool complete = after is null
            ? schema.VisitValues(before, ref total)
            : schema.VisitChanges(before, after, ref total);
        if (complete == stop || total.Count != count || total.Sum != sum)
            throw new InvalidOperationException($"配列の走査結果が不正です。完了 {complete}、件数 {total.Count}、合計 {total.Sum}");
        return total.Count;
    }

    internal static void Child(bool generated)
    {
        var before = Input(_ => false);
        var after = Input(i => i % 10 == 0);
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        Visit(generated ? OrderBatch.StructureSchema : Define(), before, after, false, 1_000, 1_000);
        long ticks = Stopwatch.GetTimestamp() - start;
        long bytes = GC.GetAllocatedBytesForCurrentThread() - allocated;
        Console.WriteLine($"{ticks} {bytes}");
    }

    internal static void Measure(Measurements run)
    {
        var source = new FileInfo(Path.Combine(AppContext.BaseDirectory, "OrderBatch.StructureSchema.g.cs"));
        Console.WriteLine($"# OrderBatch の生成ソース {source.Length} B、{File.ReadLines(source.FullName).Count()} 行");
        Console.WriteLine($"# 位置照合 {Size} 件、各要素に 3 項目、初回は別プロセスで 3 標本、予熱後は交互に 7 組");
        var baseline = new Sample[3];
        var candidate = new Sample[3];
        for (int i = 0; i < baseline.Length; i++)
        {
            baseline[i] = Startup.Cold("array-defined");
            candidate[i] = Startup.Cold("array-generated");
        }
        run.Print("array/startup", "defined", baseline, baseline, long.MaxValue);
        run.Print("array/startup", "generated", candidate, baseline, long.MaxValue);

        var defined = Define();
        var generated = OrderBatch.StructureSchema;
        var before = Input(_ => false);
        var sparse = Input(i => i % 10 == 0);
        Compare("values", null, false, 30_000, 199_985_000);
        Compare("values-first", null, true, 1, 0);
        Compare("changes", sparse, false, 1_000, 1_000);
        Compare("equal", Input(_ => false), false, 0, 0);
        Compare("changes-first", sparse, true, 1, 1);
        Compare("changes-last", Input(i => i == Size - 1), true, 1, 1);

        void Compare(string name, OrderBatch? after, bool stop, int count, double sum)
        {
            int Explicit() => Visit(defined, before, after, stop, count, sum);
            int Generated() => Visit(generated, before, after, stop, count, sum);
            // この比較は観測用。結果の一致だけを検査し、速度と割り当て量に上限は設けない。
            run.Pair("array/" + name, "defined", Explicit, long.MaxValue,
                "generated", Generated, long.MaxValue, double.PositiveInfinity, targetMicroseconds: 20_000);
        }
    }
}
