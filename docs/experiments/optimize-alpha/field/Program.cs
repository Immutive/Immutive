using System;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using NLedger.Utility;
#if FIELD_OPT
using Immutive.Optimize;
#endif

static class Program
{
    // Only these two consumer calls are eligible. Method groups provide an independent DLL oracle.
    static string Line(string text) => text.GetFirstLine();
    static decimal Price(string text) => QuantConnect.Parse.Decimal(text);
    static readonly Func<string,string> RawLine = NLedger.Utility.StringExtensions.GetFirstLine;
    static readonly Func<string,decimal> RawPrice = QuantConnect.Parse.Decimal;

    static string HandLine(string text)
    {
        if (string.IsNullOrEmpty(text)) return text;
        int end = text.AsSpan().IndexOfAny('\r', '\n');
        return end < 0 ? text : text[..end];
    }

    [ThreadStatic] static (string Text, decimal Value) last;
    static decimal HandPrice(string text)
    {
        if (text is not { Length: <= 128 }) return decimal.Parse(text, CultureInfo.InvariantCulture);
        if (text == last.Text) return last.Value;
        var value = decimal.Parse(text, CultureInfo.InvariantCulture);
        last = (text, value);
        return value;
    }

    static string Outcome(Func<string,decimal> parse, string text)
    {
        try { return string.Join(",", decimal.GetBits(parse(text))); }
        catch (Exception e) { return e.GetType().FullName + "/" + (e as ArgumentException)?.ParamName; }
    }

    static void Verify(string[] lines, string[] prices)
    {
#if FIELD_OPT
        var line = Optimizer.GetStatus(RawLine);
        var price = Optimizer.GetStatus(RawPrice);
        if (line != OptimizationKind.FirstSegment || price != OptimizationKind.InvariantNumber)
            throw new Exception($"Expected active optimizations, got {line}/{price}");
        Console.WriteLine($"active: {line}, {price}");
#else
        if (typeof(Program).Assembly.GetReferencedAssemblies().Any(a => a.Name == "Immutive.Optimize"))
            throw new Exception("Unexpected optimizer dependency");
#endif
        foreach (var t in lines.Concat(new string[] {null, "", "\r", "\n", "\r\n", "a", "先頭\n末尾", "a\0b\rc"}))
            if (RawLine(t) != Line(t) || RawLine(t) != HandLine(t)) throw new Exception("Line mismatch");
        foreach (var t in prices.Concat(new string[] {null, "", "abc", "1.23", new string("1.23".AsSpan()),
                 "-0.00", "0.000", " 1,234.000 ", new string('0',129), new string('9',40), "1.23"}))
            if (Outcome(RawPrice,t) != Outcome(Price,t) || Outcome(RawPrice,t) != Outcome(HandPrice,t))
                throw new Exception("Decimal mismatch");
        Console.WriteLine("DLL oracle: values, decimal bits, exception type and parameter OK");
    }

    static void First<T>(string name, Func<string,T> call, string input)
    {
        long bytes = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        var value = call(input);
        double us = Stopwatch.GetElapsedTime(start).TotalMicroseconds;
        bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
        GC.KeepAlive(value);
        Console.WriteLine($"{name} first {us:F1} us {bytes} B");
    }

    static void Bench(string name, string[] inputs, params Func<string,int>[] paths)
    {
        const int n = 8192;
        string[] labels = ["consumer", "hand", "original delegate"];
        foreach (int mask in new[] {0,63})
        {
            int? expected = null;
            double[][] times = [new double[9],new double[9],new double[9]];
            long[] allocated = new long[3];
            for (int round = -3; round < 9; round++)
            for (int step = 0; step < 3; step++)
            {
                int index=(round+step+3)%3;
                var fn=paths[index];
                long bytes = GC.GetAllocatedBytesForCurrentThread();
                long start = Stopwatch.GetTimestamp();
                int sum = 0;
                for (int i = 0; i < n; i++) sum += fn(inputs[i & mask]);
                double ns = Stopwatch.GetElapsedTime(start).TotalNanoseconds;
                bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
                expected ??= sum;
                if (sum != expected) throw new Exception("Checksum mismatch");
                if (round < 0) continue;
                times[index][round] = ns / n;
                allocated[index] += bytes;
            }
            for (int index=0; index<3; index++)
            {
                var samples=times[index];
                Array.Sort(samples);
                Console.WriteLine($"{name} {(mask == 0 ? "same" : "vary")} {labels[index]} " +
                    $"{samples[4]:F1} ns/op [{samples[2]:F1}, {samples[6]:F1}] {allocated[index]/(double)(n*9):F1} B/op");
            }
        }
    }

    public static void Main()
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        var lines = Enumerable.Range(0,64).Select(i => $"Memo {i:D2}\r\n" + new string('x',1024)).ToArray();
        var prices = Enumerable.Range(0,64).Select(i => $"{1200+i}.3456").ToArray();
        // Warm both original DLL paths. First call still includes JIT of the consumer and optimizer.
        RawLine(lines[0]);
        RawPrice(prices[0]);
        First("Line", Line, lines[0]);
        First("Decimal", Price, prices[0]);
        Verify(lines, prices);
        Bench("Line", lines, t => Line(t).Length, t => HandLine(t).Length, t => RawLine(t).Length);
        Bench("Decimal", prices, t => (int)Price(t), t => (int)HandPrice(t), t => (int)RawPrice(t));
    }
}
