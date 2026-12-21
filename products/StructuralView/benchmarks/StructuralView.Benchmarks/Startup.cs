using System.Diagnostics;
using System.Reflection;
using Immutive.StructuralView;

internal static class Startup
{
    private static StructureSchema<Order> Create(bool generated) =>
        generated ? Order.StructureSchema : StructureSchema.From<Order>("order");

    // 新しいプロセスで、入力作成後から最初の差分列挙が終わるまでの費用を測る。
    internal static void Child(bool generated, Input input)
    {
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        int count = Create(generated).Compare(input.Before, input.After).Changes.Count();
        long ticks = Stopwatch.GetTimestamp() - start;
        long bytes = GC.GetAllocatedBytesForCurrentThread() - allocated;
        if (count != input.Expected.Count) throw new InvalidOperationException("初回の変更件数が不正です。");
        Console.WriteLine($"{ticks} {bytes}");
    }

    internal static Sample Cold(string method)
    {
        var start = new ProcessStartInfo(Environment.ProcessPath!) { RedirectStandardOutput = true };
        if (Path.GetFileNameWithoutExtension(start.FileName).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            start.ArgumentList.Add(Assembly.GetExecutingAssembly().Location);
        start.ArgumentList.Add("--startup");
        start.ArgumentList.Add(method);
        using var process = Process.Start(start)!;
        string output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0) throw new InvalidOperationException($"{method} の初回計測に失敗しました。");
        string[] fields = output.Trim().Split(' ');
        return new(long.Parse(fields[0]) * 1_000_000d / Stopwatch.Frequency, long.Parse(fields[1]));
    }

    internal static void Compare(Measurements run, Input input)
    {
        var reflected = Create(false);
        var generated = Create(true);
        foreach (var schema in new[] { reflected, generated })
        {
            var changes = schema.Compare(input.Before, input.After).Changes;
            if (!changes.Select(Delta.Read).SequenceEqual(input.Expected))
                throw new InvalidOperationException("生成定義または Reflection の差分が期待値と異なります。");
        }

        var source = new FileInfo(Path.Combine(AppContext.BaseDirectory, "Order.StructureSchema.g.cs"));
        Console.WriteLine($"# Order の生成ソース {source.Length} B、{File.ReadLines(source.FullName).Count()} 行、Reflection 0 B");
        run.Limit(source.Length is > 0 and <= 8192, $"生成ソースが許容範囲外です。{source.Length} B");
        var reference = new Sample[3];
        var candidate = new Sample[3];
        for (int i = 0; i < reference.Length; i++)
        {
            reference[i] = Cold("reflection");
            candidate[i] = Cold("generated");
        }
        run.Print("startup", "reflection", reference, reference, 1_000_000);
        run.Print("startup", "generated", candidate, reference, 1_000_000);
        run.Pair("warm", "reflection", () => reflected.Compare(input.Before, input.After).Changes.Count(), 100_000,
            "generated", () => generated.Compare(input.Before, input.After).Changes.Count(), 100_000, 2.5);
    }
}
