using System.Numerics;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Immutive.SemanticsAnalysis;

internal static class WordChecks
{
    // Compile each overload for binding and IL inspection only. Never invoke the subjects.
    private static string Methods(string t) => $$"""
        public static {{t}} Add({{t}} x, {{t}} y) => checked(x + y);
        public static {{t}} Sub({{t}} x, {{t}} y) => checked(x - y);
        public static {{t}} Wrap({{t}} x, {{t}} y) => unchecked(x + y);
        public static {{t}} Mask({{t}} x, {{t}} y) => (x & ~y) ^ (y | 1);
        public static {{t}} Order({{t}} x, {{t}} y)
        {
            if (x < y) return 1;
            if (x > y) return 2;
            return 3;
        }
        public static {{t}} Update({{t}} x, ref {{t}} y)
        {
            if (x >= y) y = x;
            return y;
        }
        public static {{t}} Bottom(ref {{t}} x)
        {
            {{t}} bit = x & unchecked(0 - x);
            x &= unchecked(x - 1);
            return bit;
        }
        static {{t}} Reset(ref {{t}} x) { x = 1; return 1; }
        public static {{t}} Save(ref {{t}} x, ref {{t}} y)
        {
            checked { x += Reset(ref y); }
            return y;
        }
        public static {{t}} Copy({{t}} x) => Save(ref x, ref x);
        public static {{t}} Relay(ref {{t}} x, ref {{t}} y) => Save(ref y, ref x);
        """;

    internal static void Run()
    {
        string code = "static class Words {\n" + string.Join("\n", new[] { "int", "uint", "long", "ulong" }.Select(Methods)) + """

                public static long Neg(long x) => checked(-x);
                public static long Sign(long x) => x ^ -2L;
                public static ulong Extend(ulong x) => x ^ 0xffffffffUL;
                public static ulong High(ulong x) => x ^ 0x8000000100000000UL;
            }
            struct Box { public static int operator +(int x, Box b) => x; }
            static class Init { static Init() {} public static uint Id(uint x) => x; }
            static class Bad
            {
                static int field;
                public static int Write(int x) { field = x; return x; }
                public static int Operator(int x) => x + default(Box);
                public static uint Call(uint x) => Init.Id(x);
                public static long Mixed(ulong x) => (long)x;
                public static int Readonly(in int x) => x;
                public static int Out(out int x) { x = 1; return 1; }
                public static int Generic<T>(int x) => x;
                public static int Clamp(int x) => System.Math.Clamp(x, 0, 1);
                static uint Unsigned() => 1;
                public static int Cross() => (int)Unsigned();
            }
            """;
        foreach (var session in Sessions(code))
        {
            Cases<int>(session, "int", WordKind.Int32);
            Cases<uint>(session, "uint", WordKind.UInt32);
            Cases<long>(session, "long", WordKind.Int64);
            Cases<ulong>(session, "ulong", WordKind.UInt64);
            Check(session.AnalyzeWords("Words.Neg"), [long.MinValue], (long?)null);
            Check(session.AnalyzeWords("Words.Neg"), [long.MaxValue], -long.MaxValue);
            Check(session.AnalyzeWords("Words.Sign"), [0L], -2L);
            Check(session.AnalyzeWords("Words.Extend"), [0UL], 0xffffffffUL);
            Check(session.AnalyzeWords("Words.High"), [0UL], 0x8000000100000000UL);
            foreach (string name in new[] { "Words.Add", "Words.Add(int,uint)", "Words.Add(ref long,long)",
                "Init.Id", "Bad.Call", "Bad.Mixed", "Bad.Readonly", "Bad.Out", "Bad.Generic", "Bad.Operator", "Bad.Write",
                "Bad.Clamp", "Bad.Cross" })
                Unknown(session, name);

            var save = session.AnalyzeWords("Words.Save(ref uint,ref uint)");
            Reject<ArgumentException>(() => save.Evaluate<int>([1, 1], [5, 5]));
            Reject<ArgumentException>(() => save.Evaluate<uint>([1, 1]));
            Reject<ArgumentException>(() => save.Evaluate<uint>([1, 2], [5, 5]));
        }
        foreach (var session in Sessions("""
            static class Module {
                [System.Runtime.CompilerServices.ModuleInitializer] public static void Start() {}
                public static int Id(int x) => x;
            }
            """))
            Unknown(session, "Module.Id");
    }

    private static IEnumerable<AnalysisSession> Sessions(string code)
    {
        var options = new AnalysisOptions(TrustMathClamp: true);
        foreach (var optimization in new[] { OptimizationLevel.Debug, OptimizationLevel.Release })
        {
            var compilation = CSharpCompilation.Create("WordProbes", [CSharpSyntaxTree.ParseText(code, path: "Words.cs")],
                [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: optimization));
            using var stream = new MemoryStream();
            var result = compilation.Emit(stream);
            if (!result.Success) throw new InvalidOperationException(string.Join("\n", result.Diagnostics));
            yield return new(compilation, options: options);
            yield return new(implementation: stream.ToArray(), options: options);
        }
    }

    private static void Cases<T>(AnalysisSession session, string type, WordKind kind)
        where T : unmanaged, IBinaryInteger<T>, IMinMaxValue<T>
    {
        WordSummary Get(string name, string args)
        {
            var s = session.AnalyzeWords($"Words.{name}({args})");
            if (!s.Complete || s.Kind != kind) throw new InvalidOperationException($"{s.Method} {s.Reason ?? "wrong kind"}");
            return s;
        }
        string pair = $"{type},{type}";
        var add = Get("Add", pair);
        var sub = Get("Sub", pair);
        var wrap = Get("Wrap", pair);
        var order = Get("Order", pair);
        var update = Get("Update", $"{type},ref {type}");
        var mask = Get("Mask", pair);
        var bottom = Get("Bottom", $"ref {type}");
        var save = Get("Save", $"ref {type},ref {type}");
        var copy = Get("Copy", type);
        var relay = Get("Relay", $"ref {type},ref {type}");
        Check(relay, [T.Zero, T.MaxValue], null, [T.One, T.MaxValue], "R1W0", [5, 9]);
        Check(relay, [T.MaxValue, T.MaxValue], null, [T.One, T.One], "R0W0", [5, 5]);
        Int128 min = Int128.CreateChecked(T.MinValue), max = Int128.CreateChecked(T.MaxValue);
        T? Fit(Int128 n) => n < min || n > max ? null : T.CreateChecked(n);
        var edges = new[] { T.MinValue, T.MinValue + T.One, T.Zero, T.One, T.CreateChecked(12),
            T.CreateTruncating(-1), T.MaxValue - T.One, T.MaxValue }.Distinct().ToArray();
        foreach (T x in edges)
        {
            Int128 a = Int128.CreateChecked(x);
            T bit = x == T.Zero ? T.Zero : T.One << int.CreateChecked(T.TrailingZeroCount(x));
            Check(bottom, [x], bit, [x ^ bit], "R0R0R0R0W0");
            // The target value is saved before Reset. Its write survives a failed addition.
            T? next = Fit(a + 1);
            T changed = next ?? T.One;
            Check(save, [x, x], next, [changed, changed], next == null ? "R0W0" : "R0W0W0R0", [7, 7]);
            Check(save, [x, x], next == null ? null : T.One, [next ?? x, T.One],
                next == null ? "R0W1" : "R0W1W0R1", [7, 8]);
            Check(copy, [x], next);
            foreach (T y in edges)
            {
                Int128 b = Int128.CreateChecked(y);
                Check(add, [x, y], Fit(a + b));
                Check(sub, [x, y], Fit(a - b));
                Check(wrap, [x, y], T.CreateTruncating(a + b));
                Check(order, [x, y], T.CreateChecked(a < b ? 1 : a > b ? 2 : 3));
                Check(mask, [x, y], T.CreateTruncating((a & ~b) ^ (b | 1)));
                // A by-value argument never shares its caller's cell, even if IDs coincide.
                T larger = a >= b ? x : y;
                Check(update, [x, y], larger, [x, larger], a >= b ? "R1W1R1" : "R1R1", [9, 9]);
            }
        }
    }

    private static void Check<T>(WordSummary summary, T[] inputs, T? expected, T[]? after = null,
        string accesses = "", int[]? cells = null) where T : unmanaged, IBinaryInteger<T>
    {
        var sample = summary.Evaluate(inputs, cells);
        var log = string.Concat(sample.Accesses.Select(a => $"{(a.Write ? 'W' : 'R')}{a.Parameter}"));
        if (!Nullable.Equals(sample.ReturnValue, expected) || sample.Overflow != (expected == null) ||
            !sample.After.SequenceEqual(after ?? inputs) || log != accesses)
            throw new InvalidOperationException($"{summary.Method}({string.Join(',', inputs)}) " +
                $"expected {expected} overflow={expected == null} [{string.Join(',', after ?? inputs)}] {accesses}, " +
                $"got {sample.ReturnValue} overflow={sample.Overflow} [{string.Join(',', sample.After)}] {log}");
    }

    private static void Unknown(AnalysisSession session, string name)
    {
        var s = session.AnalyzeWords(name);
        if (s.Complete || string.IsNullOrWhiteSpace(s.Reason) || !s.Exits.IsEmpty)
            throw new InvalidOperationException($"{name} must be unknown");
        Reject<InvalidOperationException>(() => s.Evaluate<int>([]));
    }

    private static void Reject<T>(Action call) where T : Exception
    {
        try { call(); }
        catch (T) { return; }
        throw new InvalidOperationException($"Expected {typeof(T).Name}");
    }
}
