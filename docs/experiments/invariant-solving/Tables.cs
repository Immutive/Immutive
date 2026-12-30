using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Text.Json;

// This path only sees factory answers and the declared ranges, not the rule bodies.
public static class Fixture
{
    public static void Run()
    {
        var tables = new[]
        {
            Observe<Grant>((a, b, c) => Grant.TryCreate(a, b, c, out _, out _)),
            Observe<Opaque>((a, b, c) => Opaque.TryCreate(a, b, c, out _, out _))
        };
        Console.WriteLine(JsonSerializer.Serialize(tables));
    }

    // First two properties fixed, last property maximized.
    static object Observe<T>(Func<int, int, int, bool> accepts)
    {
        var props = typeof(T).GetProperties(BindingFlags.Instance | BindingFlags.Public);
        if (props.Length != 3) throw new Exception("Expected three instance properties");
        var spans = props.Select(p => p.GetCustomAttribute<RangeAttribute>()!).ToArray();
        long calls = 1;
        foreach (var span in spans)
        {
            long count = (long)(int)span.Maximum - (int)span.Minimum + 1;
            if (count <= 0 || count > 2_000_000 / calls) throw new Exception("Table budget exceeded");
            calls *= count;
        }
        int[] Values(int i)
        {
            int low = (int)spans[i].Minimum, high = (int)spans[i].Maximum;
            return Enumerable.Range(low, checked(high - low + 1)).ToArray();
        }
        var xs = Values(0);
        var ys = Values(1);
        var zs = Values(2);
        var rows = new List<int?[]>();
        var timer = Stopwatch.StartNew();
        foreach (int a in xs)
        foreach (int b in ys)
        {
            int? best = null;
            foreach (int c in zs)
                if (accepts(a, b, c)) best = c;
            rows.Add([a, b, best]);
        }
        timer.Stop();
        return new { model = typeof(T).Name, inputs = props.Take(2).Select(p => p.Name), rows,
            bounds = spans.Select(p => new[] { (int)p.Minimum, (int)p.Maximum }),
            calls, ms = timer.Elapsed.TotalMilliseconds };
    }
}
