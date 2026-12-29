using System;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using Billing;
using QuantConnect;

public static class Statement
{
    public static decimal Amount(string text) => decimal.Parse(text, CultureInfo.InvariantCulture);
    public static string FirstLine(string text) => string.IsNullOrEmpty(text)
        ? text : text.Split(new[] { '\r', '\n' }).FirstOrDefault();
}

internal static class Program
{
    // The lambda calls are the only ordinary call sites under test. Each survives all phases.
    static void Main(string[] args)
    {
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
        bool check = args.Contains("--check");
        Console.WriteLine("case,phase,path,n,first_ns,median_ns,median_bytes,checksum");
        Numbers<decimal>("source", Statement.Amount, s => Statement.Amount(s), check);
        Numbers<decimal>("project", Invoice.Total, s => Invoice.Total(s), check);
        Numbers<decimal>("nuget-decimal", Parse.Decimal, s => Parse.Decimal(s), check);
        Numbers<double>("nuget-double", Parse.Double, s => Parse.Double(s), check);

        string[] lines = Enumerable.Range(0, 64).Select(i => $"Ref {i:D2}\r\ntrail\nmore").ToArray();
        Trial<string>("lines", Statement.FirstLine, s => Statement.FirstLine(s), First, lines,
            [null, "", "plain", "\r", "\n", "\nabc", "ab\n", "ab\r\ncd", "a\0b\rc", "🙃\n🙃"], check);
    }

    static string First(string s)
    {
        if (string.IsNullOrEmpty(s)) return s;
        int end = s.AsSpan().IndexOfAny('\r', '\n');
        return end < 0 ? s : s[..end];
    }

    static void Numbers<T>(string name, Func<string, T> raw, Func<string, T> site, bool check)
    {
        // Hand baseline is deliberately single-threaded, with one cached successful value.
        bool valid = false;
        string last = null;
        T value = default;
        T Manual(string text)
        {
            if (valid && last == text) return value;
            value = raw(text);
            last = text;
            valid = true;
            return value;
        }

        var amounts = Enumerable.Range(0, 64).Select(i => $"1234{i:D2}.75").ToArray();
        Trial(name, raw, site, Manual, amounts,
            [null, "", " ", "0", "-0", "+0.00", "-0.00", "12.30", "12.3", "1,234.56", "123,45",
             "NaN", "Infinity", "1e-2", "١٢", new string('9', 48), "bad", "12.3", new string('0', 1024)], check);
    }

    static void Trial<T>(string name, Func<string, T> raw, Func<string, T> site, Func<string, T> manual,
        string[] input, string[] edge, bool check)
    {
        (string Label, Func<string, T> Call)[] paths = [("delegate", raw), ("site", site), ("hand", manual)];
        foreach (var path in paths) Batch(path.Call, input, 0, 4096);
        int n = check ? 1024 : 131072;
        int batches = check ? 3 : 7;
        var equal = input.Select(_ => new string(input[0].AsSpan())).ToArray();
        foreach (var (phase, values, mask) in new[] {
            ("repeat", input, 0), ("cycle64", input, 63), ("repeat2", input, 0), ("equal64", equal, 63)
        })
        {
            var times = new double[paths.Length, batches];
            var bytes = new double[paths.Length, batches];
            int? expected = null;
            for (int round = 0; round < batches; round++)
            for (int k = 0; k < paths.Length; k++)
            {
                int p = (k + round) % paths.Length;
                var result = Batch(paths[p].Call, values, mask, n);
                expected ??= result.Hash;
                if (expected != result.Hash) throw new Exception($"{name}/{phase}/{paths[p].Label}: checksum");
                times[p, round] = result.Ns;
                bytes[p, round] = result.Bytes;
            }
            for (int p = 0; p < paths.Length; p++)
            {
                double Median(double[,] values) => Enumerable.Range(0, batches)
                    .Select(i => values[p, i]).Order().ElementAt(batches / 2);
                Console.WriteLine(FormattableString.Invariant(
                    $"{name},{phase},{paths[p].Label},{n*batches},{times[p,0]:F2},{Median(times):F2},{Median(bytes):F2},{expected}"));
            }
        }

        // Exact oracles run after timing, so invalid inputs cannot skew initial learning.
        foreach (var s in input.Concat(edge))
        foreach (var text in new[] { s, s, s is null ? null : new string(s.AsSpan()) })
        {
            string want = Observe(raw, text);
            foreach (var path in paths[1..])
            {
                string got = Observe(path.Call, text);
                if (got != want) throw new Exception($"{name}/{path.Label}: {text}: got {got}, want {want}");
            }
        }
    }

    static (double Ns, double Bytes, int Hash) Batch<T>(Func<string, T> call, string[] input, int mask, int n)
    {
        int hash = 0;
        long before = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        for (int i = 0; i < n; i++)
        {
            T v = call(input[i & mask]);
            int h = typeof(T) == typeof(string) ? ((string)(object)v)[^1] : v.GetHashCode();
            hash = unchecked(hash * 31 + h);
        }
        long ticks = Stopwatch.GetTimestamp() - start;
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        return (ticks * 1e9 / Stopwatch.Frequency / n, (double)allocated / n, hash);
    }

    static string Observe<T>(Func<string, T> call, string text)
    {
        try
        {
            return call(text) switch
            {
                decimal d => string.Join(",", decimal.GetBits(d)),
                double d => BitConverter.DoubleToInt64Bits(d).ToString("X16"),
                string s => $"string:{ReferenceEquals(s, text)}:{ReferenceEquals(s, call(text))}:{s}",
                null => "null",
                _ => throw new InvalidOperationException()
            };
        }
        catch (Exception ex) when (ex is ArgumentException or OverflowException or FormatException)
        {
            return $"{ex.GetType()}:{(ex as ArgumentException)?.ParamName}";
        }
    }
}
