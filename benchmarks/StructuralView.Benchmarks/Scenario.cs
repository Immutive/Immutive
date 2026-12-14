using Immutive.StructuralView;

internal sealed class Scenario(StructureSchema<Order> schema, Counters calls, bool keyed, bool selected, Pattern pattern)
{
    private readonly string name = $"{(keyed ? "key" : "index")}/{(selected ? "price" : "full")}/{pattern}";

    private StructureComparison Compare(Input input) => schema.Compare(input.Before, input.After);

    private int Visit(Input input, bool stop, List<Delta>? trace = null)
    {
        var visitor = new Visitor(stop, trace);
        bool completed = schema.VisitChanges(input.Before, input.After, ref visitor);
        if (completed == (stop && input.Expected.Count > 0))
            throw new InvalidOperationException($"{name} N={input.Before.Items.Count} 停止状態が不正です。");
        return visitor.Count;
    }

    // 同じ入力で、経路・変更前後の実値・順序・停止位置を計測前に検証する。
    internal StructureComparison Validate(Input input)
    {
        int size = input.Before.Items.Count;
        void Check(bool ok, string operation)
        {
            if (!ok) throw new InvalidOperationException($"{name} N={size} {operation} が期待値と異なります。");
        }

        void CheckCalls(int rows, string operation, bool reuse = false)
        {
            int quantities = selected ? 0 : rows;
            Check(calls.Keys == (keyed && !reuse ? size * 2 : 0) &&
                calls.Prices == rows * 2 && calls.Quantities == quantities * 2 &&
                calls.Comparisons == rows + quantities, $"{operation} の評価回数 ({calls})");
            calls.Reset();
        }

        var trace = new List<Delta>();
        calls.Reset();
        Visit(input, false, trace);
        Check(trace.SequenceEqual(input.Expected), "全走査");
        CheckCalls(size, "全走査");
        trace.Clear();
        Visit(input, true, trace);
        Check(trace.SequenceEqual(input.Expected.Take(1)), "停止");
        CheckCalls(input.RowsUntilFirst, "停止");
        Check(Compare(input).HasChanges == (input.Expected.Count > 0), "変更有無");
        CheckCalls(input.RowsUntilFirst, "変更有無");
        var held = Compare(input);
        Check(held.Changes.Select(Delta.Read).SequenceEqual(input.Expected), "詳細");
        CheckCalls(size, "詳細");
        Check(held.Changes.Select(Delta.Read).SequenceEqual(input.Expected), "再列挙");
        CheckCalls(0, "再列挙", reuse: true);
        return held;
    }

    internal void Measure(Measurements run, Input input, StructureComparison held)
    {
        int changes = input.Expected.Count;
        long visitBudget = 6500 + (keyed ? 7000 : 0) + (selected ? 4500 : 0);
        long countBudget = 50_000 + Math.Min(20_000, changes * 2000) + changes * 1600;
        run.Pair(name, "count", () => Compare(input).Changes.Count(), countBudget,
            "visit", () => Visit(input, false), visitBudget, 1.5, calls);
        run.Pair(name, "has", () => Compare(input).HasChanges ? 1 : 0, 50_000,
            "stop", () => Visit(input, true), visitBudget, 2, calls);

        long retained = Measurements.Retained(() =>
        {
            var result = Compare(input);
            Details(result);
            return result;
        });
        run.Pair(name, "details", () => Details(Compare(input)), countBudget + changes * 400,
            "reuse", () => Details(held), 512, 0.5, calls, retained);
        if (pattern == Pattern.Sparse) MeasureOutput(run, input, held);
    }

    private static int Details(StructureComparison comparison)
    {
        int sum = 0;
        foreach (var change in comparison.Changes)
        {
            var delta = Delta.Read(change);
            sum += delta.Row + (int)(2 * (delta.After - delta.Before));
        }
        return sum;
    }

    private void MeasureOutput(Measurements run, Input input, StructureComparison held)
    {
        foreach (var (ui, format) in new[] { ("ja-JP", "ja-JP"), ("en-US", "en-US"), ("ja-JP", "de-DE") })
        {
            var style = new StructureStyle { UICulture = new(ui), Culture = new(format) };
            string Write()
            {
                using var writer = new StringWriter { NewLine = "\n" };
                held.WriteMarkdown(writer, style);
                return writer.ToString();
            }

            calls.Reset();
            var text = held.RenderMarkdown(style);
            if (text != Write() || !text.Contains(ui == "ja-JP" ? "単価" : "Unit price") ||
                !input.Expected.All(d => text.Contains(d.Before.ToString("N2", style.Culture)) &&
                                         text.Contains(d.After.ToString("N2", style.Culture))))
                throw new InvalidOperationException($"{name} {ui}/{format} 表示が期待値と異なります。");
            if (calls.Keys + calls.Prices + calls.Quantities + calls.Comparisons != 0)
                throw new InvalidOperationException($"{name} 表示時に再評価されました。{calls}");
            long output = Measurements.Retained(Write);
            run.Pair($"{name}/{ui}/{format}", "markdown", () => held.RenderMarkdown(style).Length, 65_000,
                "writer", () => Write().Length, 65_000, 2, calls, output);
        }
    }
}
