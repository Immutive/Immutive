using System.Numerics;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Immutive.SemanticsAnalysis;

internal static class DivisionChecks
{
    private static readonly AnalysisOptions Budget = new(2_000_000);

    internal static void Run()
    {
        Cases<int>("int", "", 32);
        Cases<uint>("uint", "U", 32);
        Cases<long>("long", "L", 64);
        Cases<ulong>("ulong", "UL", 64);
        Console.WriteLine("Passed signed and unsigned power-of-two quotients, remainders and fixed points.");
    }

    private static void Cases<T>(string t, string suffix, int width)
        where T : unmanaged, IBinaryInteger<T>, IMinMaxValue<T>
    {
        Int128 min = Int128.CreateChecked(T.MinValue), max = Int128.CreateChecked(T.MaxValue);
        bool signed = min < 0;
        int powers = signed ? width - 1 : width;
        string methods = string.Join("\n", Enumerable.Range(0, powers).Select(k => $$"""
            static {{t}} Q{{k}}({{t}} x) => checked(x / {{1UL << k}}{{suffix}});
            static {{t}} R{{k}}({{t}} x) => checked(x % {{1UL << k}}{{suffix}});
            """));
        if (signed) methods += $$"""

            static {{t}} Neg({{t}} x) => x / -1{{suffix}};
            static {{t}} Sign({{t}} x) => x % {{t}}.MinValue;
            """;
        if (t == "long") methods += "static long NegativeExtension(long x) => x / -2147483648L;";
        string code = $$"""
            static class D
            {
                {{methods}}
                static {{t}} Zero({{t}} x) => 0;
                static {{t}} Id({{t}} x) => x;
                static {{t}} Smaller({{t}} x) => x / 16384 < x ? 1{{suffix}} : 0{{suffix}};
                static {{t}} Positive({{t}} x) => x > 0 ? 1{{suffix}} : 0{{suffix}};
                static {{t}} Shorter({{t}} x) => x % 16384 < x ? 1{{suffix}} : 0{{suffix}};
                static {{t}} Large({{t}} x) => x >= 16384 ? 1{{suffix}} : 0{{suffix}};
                static {{t}} Fixed({{t}} x) => x / 16384 == x ? 1{{suffix}} : 0{{suffix}};
                static {{t}} Wrapped({{t}} x) => (x / 16384) ^ 1;
                static {{t}} Toggle({{t}} x) => x ^ 1;
                static {{t}} IsZero({{t}} x) => x == 0 ? 1{{suffix}} : 0{{suffix}};
                static {{t}} Mask({{t}} x) => x & 7;
                static {{t}} Local({{t}} x) { {{t}} d = 8; return x / d; }
                static {{t}} Cast({{t}} x) => x / ({{t}})(byte)8;
                static {{t}} Pair(ref {{t}} x, ref {{t}} y) { x /= 8; y %= 8; return x; }
                static {{t}} Commit(ref {{t}} x, {{t}} y) { x = x / 8; return checked(y + 1) % 8; }
                static {{t}} Dynamic({{t}} x, {{t}} d) => x / d;
                static {{t}} DynamicRem({{t}} x, {{t}} d) => x % d;
                static {{t}} Three({{t}} x) => x / 3;
                static {{t}} Five({{t}} x) => x % 5;
                static {{t}} ZeroDiv({{t}} x) { {{t}} d = 0; return x / d; }
                static {{t}} ZeroRem({{t}} x) { {{t}} d = 0; return x % d; }
                static {{t}} BadPath({{t}} x) => x / (x == 0 ? 8{{suffix}} : 0{{suffix}});
            }
            """;
        var compilation = CSharpCompilation.Create("Division", [CSharpSyntaxTree.ParseText(code, path: "D.cs")],
            [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var sessions = new List<AnalysisSession> { new(compilation) };
        foreach (var mode in new[] { OptimizationLevel.Debug, OptimizationLevel.Release })
        {
            using var image = new MemoryStream();
            var emitted = compilation.WithOptions(compilation.Options.WithOptimizationLevel(mode)).Emit(image);
            Require(emitted.Success, string.Join("\n", emitted.Diagnostics));
            sessions.Add(new(implementation: image.ToArray()));
        }

        WordSummary[] Read(string name, Frequency overflow = Frequency.Never)
        {
            var summaries = sessions.Select(s => s.AnalyzeWords("D." + name)).ToArray();
            foreach (var s in summaries)
                Require(s.Complete && s.Classify(WordEvent.Overflow).Frequency == overflow,
                    $"{t} {name} {s.Reason ?? "wrong overflow frequency"}");
            foreach (var il in summaries.Skip(1))
                Require(summaries[0].Compare(il, options: Budget).Verdict == Verdict.Proved, $"{t} {name} source vs IL");
            return summaries;
        }

        // Divide only the nonnegative magnitude in a wider type, then reconstruct the signed remainder.
        static (T Q, T R) Expected(Int128 x, Int128 d)
        {
            Int128 q = Int128.Abs(x) / d;
            if (x < 0) q = -q;
            return (T.CreateChecked(q), T.CreateChecked(x - q * d));
        }
        IEnumerable<T> Inputs(Int128 d)
        {
            Int128[] centers = [min, min + d, -2 * d, -d, -8, 0, 8, d, 2 * d, max - d, max];
            return centers.SelectMany(x => new[] { x - 1, x, x + 1 }).Distinct()
                .Where(x => min <= x && x <= max).Select(T.CreateChecked);
        }

        var zero = Read("Zero")[0];
        var id = Read("Id")[0];
        UInt128 count = UInt128.One << width;
        for (int k = 0; k < powers; k++)
        {
            Int128 d = Int128.One << k;
            var div = Read("Q" + k);
            var rem = Read("R" + k);
            // For d > 1 a nonzero quotient has strictly smaller magnitude.
            // A low-bit-first equality can exhaust the budget even for x / 16384 == x.
            var fixedPoints = div[0].SubstitutionCondition(id, 0);
            Require(fixedPoints.Count == (k == 0 ? count : 1) && fixedPoints.Accepts(T.Zero),
                $"{t} fixed points of division by {d}: {fixedPoints.Reason}");
            var qZero = div[0].SubstitutionCondition(zero, 0);
            var rZero = rem[0].SubstitutionCondition(zero, 0);
            var same = rem[0].SubstitutionCondition(id, 0);
            // The remainder equals x iff the quotient is zero. All multiples have zero remainder.
            Require(qZero.Count == (UInt128)(signed ? 2 * d - 1 : d) && rZero.Count == count >> k && same.Count == qZero.Count,
                $"{t} divisor {d} zero sets {qZero.Reason} {rZero.Reason}");
            foreach (var x in Inputs(d))
            {
                var (q, r) = Expected(Int128.CreateChecked(x), d);
                Require(qZero.Accepts(x) == (q == T.Zero) && rZero.Accepts(x) == (r == T.Zero) &&
                    same.Accepts(x) == (r == x), $"{t} {x} at {d}");
                foreach (var s in div) Sample(s, [x], q);
                foreach (var s in rem) Sample(s, [x], r);
            }
        }

        var wrapped = Read("Wrapped")[0].SubstitutionCondition(Read("Toggle")[0], 0);
        Require(wrapped.Count == 1 && wrapped.Accepts(T.Zero), t + " indirect bit dependency");
        foreach (var (guard, expected) in new[] { ("Fixed", "IsZero"), ("Smaller", "Positive"), ("Shorter", "Large") })
        {
            var left = Read(guard);
            var right = Read(expected);
            for (int i = 0; i < left.Length; i++)
                Require(left[i].Compare(right[i]).Verdict == Verdict.Proved, $"{t} {guard} vs {expected}");
        }
        var byEight = Read("Q3")[0];
        Require(byEight.Compare(Read("Local")[0], options: Budget).Verdict == Verdict.Proved, t + " constant local");
        // The source conversion is outside the supported fragment. In the emitted IL it has folded to 8.
        Require(!sessions[0].AnalyzeWords("D.Cast").Complete, t + " unsupported byte conversion");
        foreach (var il in sessions.Skip(1))
            Require(byEight.Compare(il.AnalyzeWords("D.Cast"), options: Budget).Verdict == Verdict.Proved, t + " folded IL");
        var mask = Read("R3")[0].Compare(Read("Mask")[0], options: Budget);
        Require(signed ? mask.Verdict == Verdict.Refuted && mask.Counterexample is { } witness &&
            (witness.InputBits[0] >> (width - 1)) == 1 && (witness.InputBits[0] & 7) != 0 :
            mask.Verdict == Verdict.Proved, t + " remainder vs mask");
        var pair = Read("Pair");
        foreach (var s in pair)
            Sample(s, [T.CreateChecked(41), T.CreateChecked(18)], T.CreateChecked(5),
                [T.CreateChecked(5), T.CreateChecked(2)], "R0W0R1W1R0", [3, 7]);
        var commit = Read("Commit", Frequency.May);
        foreach (var x in Inputs(8))
        {
            var (q, r) = Expected(Int128.CreateChecked(x), 8);
            T shared = Expected(Int128.CreateChecked(q), 8).R;
            foreach (var s in pair)
            {
                Sample(s, [x, x], q, [q, r], "R0W0R1W1R0", [3, 7]);
                Sample(s, [x, x], shared, [shared, shared], "R0W0R0W0R0", [3, 3]);
            }
            T? result = x == T.MaxValue ? null : Expected(Int128.CreateChecked(x) + 1, 8).R;
            foreach (var s in commit) Sample(s, [x, x], result, [q, x], "R0W0");
        }

        // A literal zero divisor would be a C# compile error. Use a zero-valued local.
        List<string> unsupported = ["Dynamic", "DynamicRem", "Three", "Five", "ZeroDiv", "ZeroRem", "BadPath"];
        if (signed) unsupported.AddRange(["Neg", "Sign"]);
        if (t == "long") unsupported.Add("NegativeExtension");
        foreach (var name in unsupported)
        foreach (var session in sessions)
        {
            var s = session.AnalyzeWords("D." + name);
            Require(!s.Complete && !string.IsNullOrWhiteSpace(s.Reason) && s.Exits.IsEmpty, $"{t} accepted {name}");
        }
        var tiny = new AnalysisOptions(1);
        Require(!new AnalysisSession(compilation, options: tiny).AnalyzeWords("D.Q3").Complete &&
            byEight.Compare(zero, options: tiny).Verdict == Verdict.Unknown &&
            byEight.Classify(WordEvent.Overflow, options: tiny).Frequency == Frequency.Unknown &&
            !byEight.SubstitutionCondition(zero, 0, options: tiny).Complete, t + " work limit");

        void Sample(WordSummary summary, T[] input, T? expected, T[]? after = null, string accesses = "", int[]? cells = null)
        {
            var actual = summary.Evaluate(input, cells);
            if (!Nullable.Equals(expected, actual.ReturnValue) || actual.Overflow != (expected == null) ||
                !actual.After.SequenceEqual(after ?? input) ||
                string.Concat(actual.Accesses.Select(a => $"{(a.Write ? 'W' : 'R')}{a.Parameter}")) != accesses)
                throw new InvalidOperationException($"{t} {summary.Method}({string.Join(',', input)}) expected {expected}, got {actual}");
        }
    }

    private static void Require(bool valid, string message)
    {
        if (!valid) throw new InvalidOperationException(message);
    }
}
