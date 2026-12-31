using System.Diagnostics;
using System.Globalization;

namespace Optics;

internal static class Program
{
    internal sealed record Method<T>(string Name, Func<Address, Focus<T, int>> Build) where T : class;
    internal static readonly Method<Station>[] Stations =
        [new("direct", Direct.Slots), new("fields", Fields.Slots), new("composed", Composed.Slots)];
    internal static readonly Method<Folder>[] Orders =
        [new("direct", Direct.Quantity), new("fields", Fields.Quantity), new("composed", Composed.Quantity)];

    private static object? sink;
    private static int value;

    public static void Main(string[] args)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        Checks.Run();
        if (args is ["check"]) return;
        Console.WriteLine("runtime,model,depth,phase,method,round,order,count,nsOp,bytesOp,gen0,gen1,gen2");
        foreach (int depth in new[] { 1, 3, 10 })
        {
            Run("record", depth, Inputs.Stations(depth, true), Stations, Inputs.Accept, Checks.Check);
            Run("external", depth, Inputs.Orders(depth, true), Orders, Inputs.Accept, Checks.Check);
        }
    }

    private static void Run<T>(string model, int depth, T original, Method<T>[] methods,
        Func<T, bool> accept, Action<T, T, int, int, int> check) where T : class
    {
        var target = Inputs.Target(depth);
        foreach (string phase in new[] { "prepare", "get", "set", "commit", "fresh" })
        {
            int n = depth == 10 ? 128 : 512;
            Action[] actions = new Action[methods.Length];
            for (int i = 0; i < methods.Length; i++)
            {
                var method = methods[i];
                var path = method.Build(target);
                var sample = path.Set(original, 4);
                if (path.Get(original) != 3 || !accept(sample)) throw new Exception();
                check(original, sample, depth, 1, 4);
                T Commit(Focus<T, int> focus)
                {
                    var next = focus.Set(original, 4);
                    return accept(next) ? next : throw new Exception();
                }
                actions[i] = phase switch
                {
                    "prepare" => () => sink = method.Build(target),
                    "get" => () => value = path.Get(original),
                    "set" => () => sink = path.Set(original, 4),
                    "commit" => () => sink = Commit(path),
                    "fresh" => () => sink = Commit(method.Build(target)),
                    _ => throw new Exception()
                };
                for (int j = 0; j < n; j++) actions[i]();
            }

            for (int round = 0; round < 12; round++)
            for (int order = 0; order < 3; order++)
            {
                int index = (round / 2 + (round % 2 == 0 ? order : 2 - order)) % 3;
                var action = actions[index];
                int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2);
                long alloc = GC.GetAllocatedBytesForCurrentThread();
                long start = Stopwatch.GetTimestamp();
                for (int j = 0; j < n; j++) action();
                double ns = Stopwatch.GetElapsedTime(start).TotalNanoseconds / n;
                double bytes = (GC.GetAllocatedBytesForCurrentThread() - alloc) / (double)n;
                g0 = GC.CollectionCount(0) - g0;
                g1 = GC.CollectionCount(1) - g1;
                g2 = GC.CollectionCount(2) - g2;
                if (phase == "get" && value != 3) throw new Exception();
                if (phase is "set" or "commit" or "fresh") check(original, (T)sink!, depth, 1, 4);
                Console.WriteLine($"{Environment.Version},{model},{depth},{phase},{methods[index].Name},{round},{order},{n},{ns:F3},{bytes:F3},{g0},{g1},{g2}");
            }
        }
    }
}
