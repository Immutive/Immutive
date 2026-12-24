using System.Diagnostics;
using Node = Interning.Expression;

namespace Interning;

// Persistent root updates. Each input changes the symbol or keeps it. Child pairs
// have independent origins and equal structure. Queries vary the comparison partner.
internal static class Edits
{
    static Node Shape(int depth) => depth == 1 ? new(0) : new(depth, Shape(depth - 1), Shape(depth - 1));

    static void Trial(string mode, int density, int repeats, int round)
    {
        const int n = 10_000;
        var input = new[] { Shape(4), Shape(4) };
        var roots = new Node[n];
        int matches = 0, expected = 0;
        var startBytes = GC.GetAllocatedBytesForCurrentThread();
        var start = Stopwatch.GetTimestamp();
        var deep = new Deep(shortcut: true);
        var ctx = mode == "bound" ? InterningContext.CreateStrong() : null;
        var a = ctx == null ? default : Node.Bind(ctx, input[0]);
        var b = ctx == null ? default : Node.Bind(ctx, input[1]);
        int symbol = 0;
        for (int i = 0; i < n; ++i)
        {
            if (i % (100 / density) == 0) ++symbol;
            var root = ctx == null ? new Node(symbol, input[i & 1], input[1 - (i & 1)])
                                   : Node.Join(ctx, symbol, a, b).Value!;
            roots[i] = root;
            for (int j = 0; j < repeats; j++)
            {
                var prior = roots[Math.Max(0, i - 1 - j % 4)];
                if (ctx == null ? deep.Equals(root, prior) : ReferenceEquals(root, prior)) ++matches;
            }
        }
        double ns = Stopwatch.GetElapsedTime(start).TotalNanoseconds / n;
        double bytes = (double)(GC.GetAllocatedBytesForCurrentThread() - startBytes) / n;
        for (int i = 0; i < n; ++i)
        {
            int key = i / (100 / density);
            if (roots[i].Symbol != key + 1 || !deep.Equals(roots[i].Left, input[0]) ||
                !deep.Equals(roots[i].Right, input[1])) throw new Exception("Root");
            for (int j = 0; j < repeats; j++)
                if (key == Math.Max(0, i - 1 - j % 4) / (100 / density)) ++expected;
        }
        if (matches != expected) throw new Exception("Comparison");
        if (round >= 0)
            Console.WriteLine($"{mode},{density},{repeats},{round},{ns:F2},{bytes:F2},{matches}");
        GC.KeepAlive(ctx);
    }

    internal static void Run()
    {
        string[] methods = ["raw", "bound"];
        foreach (int density in new[] {1,10,100})
        foreach (int repeats in new[] {0,1,16})
        for (int r = -2; r < 10; r++)
        {
            foreach (string mode in methods) Trial(mode, density, repeats, r);
            Array.Reverse(methods);
        }
    }
}
