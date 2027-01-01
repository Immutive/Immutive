using System.Numerics;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Immutive.SemanticsAnalysis;

internal static class ShiftChecks
{
    private static readonly string[] Operators = ["<<", ">>", ">>>"];

    internal static void Run()
    {
        Fixed<int>("int", 32);
        Fixed<uint>("uint", 32);
        Fixed<long>("long", 64);
        Fixed<ulong>("ulong", 64);
        Variable();
        Console.WriteLine("Passed fixed and variable shifts, masked counts and reference updates.");
    }

    // Use Euclidean residues for counts and floor division for signed right shift.
    // A 64-bit unsigned input times 2^63 still fits in Int128.
    private static int Residue(int n, int width) => (n % width + width) % width;
    private static T Expected<T>(T value, string op, int count, int width) where T : unmanaged, IBinaryInteger<T>
    {
        Int128 x = Int128.CreateChecked(value), d = Int128.One << Residue(count, width);
        return T.CreateTruncating(op switch
        {
            "<<" => x * d,
            ">>" => x < 0 ? (x + 1) / d - 1 : x / d,
            ">>>" => (x < 0 ? x + (Int128.One << width) : x) / d,
            _ => throw new ArgumentException(op)
        });
    }

    private static int[] Counts(int w) =>
        [.. Enumerable.Range(0, w), -1, -w, -w - 3, w, w + 1, 2 * w + 7, int.MinValue, int.MaxValue];

    private static void Fixed<T>(string t, int width) where T : unmanaged, IBinaryInteger<T>, IMinMaxValue<T>
    {
        int[] counts = Counts(width);
        var methods = Operators.SelectMany((op, i) => counts.Select((n, j) =>
            $"static {t} S{i}_{j}({t} x) => checked(x {op} {n});"));
        var updates = Operators.Select((op, i) =>
            $"static {t} A{i}(ref {t} x) {{ checked {{ x {op}= {-width - 3}; }} return x; }}");
        bool signed = T.MinValue < T.Zero;
        var sessions = Sessions($"static {t} Zero({t} x) => 0;\n" +
            $"static {t} Ones({t} x) => {(signed ? "-1" : t + ".MaxValue")};\n" + string.Join("\n", methods.Concat(updates)));
        var zero = Read(sessions, "Zero")[0];
        var ones = Read(sessions, "Ones")[0];
        T[] values = [T.MinValue, T.MinValue + T.One, T.MaxValue, T.MaxValue - T.One,
            T.Zero, T.One, T.CreateTruncating(-1), T.CreateTruncating(-9), T.CreateTruncating(0xABCDEF0187654321UL)];
        foreach (var (i, op) in Operators.Index())
        {
            var assignment = Read(sessions, $"A{i}");
            foreach (T x in values)
            {
                T y = Expected(x, op, -width - 3, width);
                foreach (var s in assignment) Sample(s, [x], y, [y], "R0W0R0");
            }
            foreach (var (j, n) in counts.Index())
            {
                var shifts = Read(sessions, $"S{i}_{j}");
                var zeros = shifts[0].SubstitutionCondition(zero, 0);
                var full = shifts[0].SubstitutionCondition(ones, 0);
                int k = Residue(n, width);
                // Only sign extension can produce all ones after a nonzero shift.
                UInt128 size = UInt128.One << k;
                Require(zeros.Count == size && full.Count == (k == 0 || signed && op == ">>" ? size : 0),
                    $"{t} {op} {n} zero/all-ones sets: {zeros.Reason} {full.Reason}");
                // Probe both zero-set boundaries, including the sign bit.
                foreach (T x in values.Concat(new[] { k, width - k }.SelectMany(p =>
                    new[] { T.CreateTruncating((Int128.One << p) - 1), T.CreateTruncating(Int128.One << p) })))
                {
                    T y = Expected(x, op, n, width);
                    Require(zeros.Accepts(x) == (y == T.Zero) && full.Accepts(x) == (y == T.AllBitsSet),
                        $"{t} {x} {op} {n} membership");
                    foreach (var s in shifts) Sample(s, [x], y);
                }
            }
        }
    }

    private static void Variable()
    {
        int[] fixedCounts = [13, 30, 31];
        var methods = Operators.Select((op, i) => $$"""
            static int V{{i}}(int x, int n) => checked(x {{op}} n);
            static int C{{i}}(int x, int n) => x {{op}} {{fixedCounts[i]}};
            static int A{{i}}(ref int x, ref int n) { x {{op}}= n; return x; }
            """);
        const string extra = """
            static int Count(ref int n) { int old = n; n = 1; return checked(old + 1); }
            static int Nested(ref int x, ref int n) { x <<= Count(ref n); return x; }
            static long Mixed(long x, int n) => x << n;
            static int Unsupported(int x, int n) => x << (n / 3);
            static int Top32(int x) => x << -1;
            static long Top64(long x) => x << -1;
            static long Negative(long x) => x >> -1;
            """;
        var sessions = Sessions(string.Join("\n", methods) + "\n" + extra, CheckIl);
        var variable = new WordSummary[3];
        int[] values = [int.MinValue, -1234567, -1, 0, 1, 7, 31, 32, int.MaxValue];
        foreach (var (i, op) in Operators.Index())
        {
            var shifts = Read(sessions, $"V{i}");
            var assignment = Read(sessions, $"A{i}");
            variable[i] = shifts[0];
            var fixedShift = Read(sessions, $"C{i}")[0];
            int k = fixedCounts[i];
            var same = variable[i].SubstitutionCondition(fixedShift, 1);
            Require(same.Count == 1U << 27 && variable[i].Compare(fixedShift,
                domain: new([new(1, 31, (ulong)k)])).Verdict == Verdict.Proved, $"{op} count condition {same.Reason}");
            foreach (int n in Counts(32))
            {
                Require(same.Accepts(n) == (Residue(n, 32) == k), $"{op} count {n}");
                int shared = Expected(n, op, n, 32);
                foreach (var s in assignment) Sample(s, [n, n], shared, [shared, shared], "R0R0W0R0", [4, 4]);
                foreach (int x in values)
                {
                    int y = Expected(x, op, n, 32);
                    foreach (var s in shifts) Sample(s, [x, n], y);
                    foreach (var s in assignment) Sample(s, [x, n], y, [y, n], "R0R1W0R0", [4, 5]);
                }
            }
        }
        var right = variable[1];
        var logical = variable[2];
        var counts = right.SubstitutionCondition(logical, 1);
        var inputs = right.SubstitutionCondition(logical, 0);
        Require(counts.Count == 1U << 27 && Counts(32).All(n => counts.Accepts(n) == (n % 32 == 0)) &&
            inputs.Count == 1U << 31 && values.All(x => inputs.Accepts(x) == (x >= 0)), "sign and count projections");
        var difference = right.Compare(logical);
        Require(difference.Verdict == Verdict.Refuted && difference.Counterexample is { } w &&
            w.InputBits[0] > int.MaxValue && w.InputBits[1] % 32 != 0, "signed vs logical witness");

        foreach (var s in Read(sessions, "Nested", Frequency.May))
        {
            // The RHS writes n before checking old+1. Only success commits the pending shift of the old x.
            Require(s.Classify(WordEvent.ExternalWrite).Frequency == Frequency.Must, "write before overflow");
            Sample(s, [3, 3], 48, [48, 48], "R0R0W0W0R0", [1, 1]);
            Sample(s, [3, -2], int.MinValue, [int.MinValue, 1], "R0R1W1W0R0", [1, 2]);
            Sample<int>(s, [3, int.MaxValue], null, [3, 1], "R0R1W1", [1, 2]);
            Sample<int>(s, [int.MaxValue, int.MaxValue], null, [1, 1], "R0R0W0", [1, 1]);
        }
        foreach (string name in new[] { "Top32", "Top64", "Negative" }) Read(sessions, name);
        foreach (var session in sessions)
            foreach (var name in new[] { "Mixed", "Unsupported" }) Rejected(session, name);
        var tiny = new AnalysisOptions(1);
        Require(right.Compare(logical, options: tiny).Verdict == Verdict.Unknown &&
            right.Classify(WordEvent.Overflow, options: tiny).Frequency == Frequency.Unknown &&
            !right.SubstitutionCondition(logical, 1, options: tiny).Complete, "shift budget");
    }

    // Preserve the stack shape and body sizes, but remove Roslyn's range guarantee.
    // These private PE copies are read as metadata only.
    private static void CheckIl(byte[] image)
    {
        Rejected(new AnalysisSession(implementation: image, options: new(1)), "V0");
        byte[] copy = (byte[])image.Clone();
        int Find(byte[] bytes)
        {
            int i = copy.AsSpan().IndexOf(bytes);
            Require(i >= 0 && i == copy.AsSpan().LastIndexOf(bytes), "unexpected Roslyn shift encoding");
            return i;
        }
        for (int i = 0; i < 3; i++)
        {
            int p = Find([2, 3, 0x1F, 31, 0x5F, (byte)(0x62 + i), 0x2A]);
            if (i == 0) copy[p + 3] = 63; // n & 63 can exceed 31
            else copy.AsSpan(p + 2, 3).Clear(); // three nops in place of ldc.i4.s 31; and
        }
        foreach (int width in new[] { 32, 64 })
            copy[Find([2, 0x1F, (byte)(width - 1), 0x62, 0x2A]) + 2] = (byte)width;
        copy[Find([2, 0x1F, 63, 0x63, 0x2A]) + 2] = 0xFF; // ldc.i4.s -1
        var session = new AnalysisSession(implementation: copy);
        Require(session.AnalyzeWords("D.A0").Complete, "unmodified method in IL fixture");
        foreach (string name in new[] { "V0", "V1", "V2", "Top32", "Top64", "Negative" }) Rejected(session, name);
    }

    private static List<AnalysisSession> Sessions(string methods, Action<byte[]>? inspect = null)
    {
        var compilation = CSharpCompilation.Create("Shift",
            [CSharpSyntaxTree.ParseText("static class D {\n" + methods + "\n}", path: "D.cs")],
            [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var sessions = new List<AnalysisSession> { new(compilation) };
        foreach (var mode in new[] { OptimizationLevel.Debug, OptimizationLevel.Release })
        {
            using var stream = new MemoryStream();
            var emitted = compilation.WithOptions(compilation.Options.WithOptimizationLevel(mode)).Emit(stream);
            Require(emitted.Success, string.Join("\n", emitted.Diagnostics));
            var image = stream.ToArray();
            sessions.Add(new(implementation: image));
            inspect?.Invoke(image);
        }
        return sessions;
    }

    private static WordSummary[] Read(List<AnalysisSession> sessions, string name, Frequency overflow = Frequency.Never)
    {
        var summaries = sessions.Select(s => s.AnalyzeWords("D." + name)).ToArray();
        foreach (var s in summaries)
            Require(s.Complete && s.Classify(WordEvent.Overflow).Frequency == overflow, $"{name}: {s.Reason}");
        foreach (var il in summaries.Skip(1))
        {
            var same = summaries[0].Compare(il);
            Require(same.Verdict == Verdict.Proved, $"{name} source vs IL: {same.Verdict} {same.Reason}");
        }
        return summaries;
    }

    private static void Rejected(AnalysisSession session, string name)
    {
        var s = session.AnalyzeWords("D." + name);
        Require(!s.Complete && s.Exits.IsEmpty && !string.IsNullOrEmpty(s.Reason), $"accepted {name}");
    }

    private static void Sample<T>(WordSummary s, T[] input, T? result, T[]? after = null, string trace = "",
        int[]? cells = null) where T : unmanaged, IBinaryInteger<T>
    {
        var actual = s.Evaluate(input, cells);
        if (!Nullable.Equals(result, actual.ReturnValue) || actual.Overflow != (result == null) ||
            !actual.After.SequenceEqual(after ?? input) ||
            string.Concat(actual.Accesses.Select(a => $"{(a.Write ? 'W' : 'R')}{a.Parameter}")) != trace)
            throw new InvalidOperationException($"{s.Method}({string.Join(',', input)}) expected {result}, got {actual}");
    }

    private static void Require(bool valid, string message)
    {
        if (!valid) throw new InvalidOperationException(message);
    }
}
