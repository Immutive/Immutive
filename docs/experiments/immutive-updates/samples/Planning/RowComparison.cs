using System;
using System.Linq;

namespace Demo;

internal static class RowComparison
{
    // 手書き側も実行時に変更項目を選び、同じ検証済みの型へ戻す。
    private struct ManualChanges
    {
        private ulong mask;
        private int start, end, workers;
        public void SetStart(int value) { start = value; mask |= 1UL; }
        public void SetEnd(int value) { end = value; mask |= 2UL; }
        public void SetWorkers(int value) { workers = value; mask |= 4UL; }
        public readonly bool HasStart => (mask & 1UL) != 0;
        public readonly bool HasEnd => (mask & 2UL) != 0;
        public readonly bool HasWorkers => (mask & 4UL) != 0;
        public readonly int GetStart(Job source) => HasStart ? start : source.Window.Start;
        public readonly int GetEnd(Job source) => HasEnd ? end : source.Window.End;
        public readonly int GetWorkers(Job source) => HasWorkers ? workers : source.Workers;
        public readonly bool IsEmpty => mask == 0;

        public readonly bool TryApply(Job source, out Job? result, out UpdateFailure? error)
        {
            ArgumentNullException.ThrowIfNull(source);
            if (IsEmpty) { result = source; error = null; return true; }
            var child = source.Window;
            if ((mask & 3UL) != 0)
            {
                if (!WorkWindow.TryCreate(GetStart(source), GetEnd(source), out var updated, out var issues))
                {
                    result = null; error = new UpdateFailure("Window", issues); return false;
                }
                child = updated;
            }
            if (!Job.TryCreate(source.Id, source.Name, child, GetWorkers(source), out var next, out var reasons))
            {
                result = null; error = new UpdateFailure("", reasons); return false;
            }
            result = next; error = null; return true;
        }
    }

    private static (ManualChanges, JobChanges) Prepare(int mask, int start, int end, int workers)
    {
        ManualChanges hand = default;
        JobChanges generated = default;
        if ((mask & 1) != 0) { hand.SetStart(start); generated.SetStart(start); }
        if ((mask & 2) != 0) { hand.SetEnd(end); generated.SetEnd(end); }
        if ((mask & 4) != 0) { hand.SetWorkers(workers); generated.SetWorkers(workers); }
        return (hand, generated);
    }

    public static void Run()
    {
        var original = Job.Create(1, "A", WorkWindow.Create(10, 20), 3);
        int[] times = [-1, 0, 10, 20, 30, 40, 60, 61];
        int[] counts = [0, 1, 3, 5, 99, 100];
        int accepted = 0, rejected = 0;
        for (int mask = 0; mask < 8; mask++)
        foreach (var start in (mask & 1) != 0 ? times : [original.Window.Start])
        foreach (var end in (mask & 2) != 0 ? times : [original.Window.End])
        foreach (var workers in (mask & 4) != 0 ? counts : [original.Workers])
        {
            var (hand, generated) = Prepare(mask, start, end, workers);
            bool ok = hand.TryApply(original, out var a, out var left);
            bool same = generated.TryApply(original, out var b, out var right) == ok;
            if (ok)
            {
                accepted++;
                same &= left is null && right is null && a != null && b != null &&
                    (a.Id, a.Name, a.Window.Start, a.Window.End, a.Workers) ==
                    (b.Id, b.Name, b.Window.Start, b.Window.End, b.Workers) &&
                    (mask != 0 || ReferenceEquals(original, b)) &&
                    ((mask & 3) != 0 || ReferenceEquals(original.Window, b.Window));
            }
            else
            {
                rejected++;
                same &= a is null && b is null && left is { } x && right is { } y &&
                    x.Path == y.Path && x.Violations.Count == y.Violations.Count && x.Violations.Count > 0 &&
                    x.Violations.Zip(y.Violations).All(pair => pair.First.Code == pair.Second.Code &&
                        pair.First.Members.SequenceEqual(pair.Second.Members));
            }
            if (!same || (original.Window.Start, original.Window.End, original.Workers) != (10, 20, 3))
                throw new InvalidOperationException($"更新結果の不一致 {mask:B3} / {start}, {end}, {workers}");
        }

        Console.WriteLine($"変更指定8通りの計 {accepted + rejected} 件で手書きと一致（成功 {accepted} 件、拒否 {rejected} 件）。");
        Console.WriteLine("成功時の TryApply の割当量（B/回、変更の準備は除外）");
        Console.WriteLine("Workers・End・Start の順で 1 が指定あり    手書き    生成");
        for (int mask = 0; mask < 8; mask++)
        {
            var (hand, generated) = Prepare(mask, 15, 40, 4);
            double manual = Allocated(() => hand.TryApply(original, out var row, out _) ? row : null);
            double auto = Allocated(() => generated.TryApply(original, out var row, out _) ? row : null);
            Console.WriteLine($"  {mask:B3}                                       {manual,7:F2} {auto,7:F2}");
        }
        // 型ごとにメタデータトークンが異なるため、ここではメソッド本体の長さだけを測る。
        static int IL(Type t) => t.GetMethod("TryApply")!.GetMethodBody()!.GetILAsByteArray()!.Length;
        Console.WriteLine($"TryApply の IL 長（バイト）  手書き {IL(typeof(ManualChanges))}、生成 {IL(typeof(JobChanges))}");
    }

    private static double Allocated(Func<Job?> apply)
    {
        const int iterations = 50_000;
        for (int i = 0; i < 2_000; i++) GC.KeepAlive(apply());
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < iterations; i++)
            GC.KeepAlive(apply() ?? throw new InvalidOperationException("成功するはずの入力が拒否されました。"));
        return (GC.GetAllocatedBytesForCurrentThread() - before) / (double)iterations;
    }
}
