using Immutive.SemanticsAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using static Immutive.SemanticsAnalysis.HeapValue;
using static Immutive.SemanticsAnalysis.HeapLocation;

internal static class HeapForChecks
{
    internal static void Run()
    {
        const string source = """
            static class Series
            {
                static int[] Build(int count, int seed)
                {
                    if (count == 1) return new[] { seed };
                    var a = new int[count];
                    unchecked
                    {
                        for (int j = 0, x = seed; j < a.Length; j++, --x) a[j] = x;
                    }
                    return a;
                }
                static int[] Pick(int[] a) => new int[3] { a[1], checked(a[0] + 1), a[2] };
                static int[] Zero(int n) => new int[] { 0, n };
                static int Step(int[] log, int seed)
                {
                    checked
                    {
                        for (int x = seed; ; ++x, log[1] = x)
                        {
                            log[0] = x;
                            if (x != seed) return x;
                        }
                    }
                }
                static int Down(int n) { int x = n; checked { x--; } return x; }
                static int Wrap(int n) { int x = n; unchecked { ++x; } return x; }
                static void Spin(int[] a) { for (;;) a[0] = 1; }

                static int Used(int n) { int x = n; return x++; }
                static void Param(int n) { --n; }
                static void Alias(int[] a) { ref int x = ref a[0]; ++x; }
                static void Element(int[] a) { a[0]--; }
                static int[] Product(int n) => new[] { n, n * n };
                static int[] Narrow() => new int[] { (byte)1 };
                static int Matrix() => new int[,] { { 1 } }.Length;
                static void Jump(int n) { for (int i = 0; i < n; i++) if (i == 2) break; }
            }
            """;
        var compilation = CSharpCompilation.Create("Series", [CSharpSyntaxTree.ParseText(source)],
            [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Release));
        using var stream = new MemoryStream();
        var emitted = compilation.Emit(stream);
        Require(emitted.Success, string.Join(Environment.NewLine, emitted.Diagnostics));
        var csharp = new AnalysisSession(compilation);
        Check(csharp, HeapModel.CSharp);
        var il = new AnalysisSession(implementation: stream.ToArray());
        Check(il, HeapModel.ImplementationIL);

        // Roslyn can omit a store of the default value in IL.
        var zero = csharp.AnalyzeHeap("Series.Zero").Evaluate(new(), Int(7));
        Require(zero.Effects is [{ Write: true, Value.Integer: 0 }, { Write: true, Value.Integer: 7 }],
            "C# explicit zero initializer");
        var optimized = il.AnalyzeHeap("Series.Zero").Evaluate(new(), Int(7));
        Require(optimized.Outcome == HeapOutcome.Returned && optimized.After.Element(1, 0) == 0 &&
            optimized.Effects is [{ Write: true, Value.Integer: 7 }], "Release IL elides zero store");
        foreach (string name in new[] { "Used", "Param", "Alias", "Element", "Product", "Narrow", "Matrix", "Jump" })
        {
            var bad = csharp.AnalyzeHeap("Series." + name);
            Require(bad is { Complete: false, Reason.Length: > 0 } &&
                bad.AnalyzeEffects().NoExternalWrite == Verdict.Unknown, "C# unsupported " + name);
        }
        Console.WriteLine("Passed heap array initializers, for loops and discarded local updates.");
    }

    private static void Check(AnalysisSession session, HeapModel model)
    {
        HeapSummary Get(string name)
        {
            var s = session.AnalyzeHeap("Series." + name);
            Require(s.Complete && s.Model == model, $"{model} {name} {s.Reason}");
            return s;
        }
        var frame = new HeapState().Array(7, 13, 17);
        var build = Get("Build");
        Require(build.AnalyzeEffects() is { NoExternalRead: Verdict.Proved, NoExternalWrite: Verdict.Proved,
            NoEscape: Verdict.Unknown }, model + " fresh array effects");
        Require(build.Evaluate(frame, Int(-1), Int(0)) is { Exception: nameof(OverflowException), Allocated.IsEmpty: true },
            model + " negative size");
        foreach (int n in Enumerable.Range(0, 7))
        foreach (int seed in new[] { int.MinValue, -1, 0, 2, int.MaxValue })
        {
            var r = build.Evaluate(frame, Int(n), Int(seed));
            string label = $"{model} Build({n},{seed})";
            Require(r.Outcome == HeapOutcome.Returned && r.Allocated.Length == 1 &&
                r.Escaped.SequenceEqual(r.Allocated) && r.ReturnValue == Ref(r.Allocated[0]), label);
            int id = r.Allocated[0];
            Require(id != 7 && r.After.Length(id) == n && r.After.Length(7) == 2 &&
                r.After.Element(7, 0) == 13 && r.After.Element(7, 1) == 17 &&
                r.Effects.All(e => !e.External) && r.Effects.Length == (n == 1 ? 1 : 2 * n + 1), label + " frame");
            for (int i = 0; i <= n; i++)
            {
                if (n != 1)
                    Require(!r.Effects[2 * i].Write && r.Effects[2 * i].Location == Length(id), label + " guard");
                if (i == n) break;
                var store = r.Effects[n == 1 ? 0 : 2 * i + 1];
                int expected = unchecked(seed - i);
                Require(store.Write && store.Location == Element(id, i) && store.Value == Int(expected) &&
                    store.DataDependencies.SequenceEqual([Argument(1)]) && r.After.Element(id, i) == expected, label);
            }
        }

        var pick = Get("Pick");
        var ok = pick.Evaluate(frame.Array(1, 8, 4, 6), Ref(1));
        Require(ok.Outcome == HeapOutcome.Returned && ok.Allocated.Length == 1 && ok.Escaped.SequenceEqual(ok.Allocated),
            model + " initializer result");
        int a = ok.Allocated[0];
        Require(ok.ReturnValue == Ref(a) && ok.After.Length(a) == 3 && ok.After.Element(a, 0) == 4 &&
            ok.After.Element(a, 1) == 9 && ok.After.Element(a, 2) == 6 &&
            ok.Effects.Select(e => (e.Location, e.Write)).SequenceEqual([(Element(1, 1), false), (Element(a, 0), true),
                (Element(1, 0), false), (Element(a, 1), true), (Element(1, 2), false), (Element(a, 2), true)]),
            model + " initializer order");
        var fail = pick.Evaluate(frame.Array(1, int.MaxValue, 4, 6), Ref(1));
        Require(fail.Exception == nameof(OverflowException) && fail.ReturnValue == null && fail.Escaped.IsEmpty &&
            fail.Allocated.Length == 1 && fail.Allocated[0] == a && fail.After.Length(a) == 3 &&
            fail.After.Element(a, 0) == 4 && fail.After.Element(a, 1) == 0 && fail.After.Element(a, 2) == 0 &&
            fail.Effects.Select(e => (e.Location, e.Write)).SequenceEqual(ok.Effects.Take(3).Select(e => (e.Location, e.Write))),
            model + " initializer fault prefix");
        Require(pick.Evaluate(frame, Null) is { Exception: nameof(NullReferenceException), Allocated.Length: 1,
            Escaped.IsEmpty: true, Effects.IsEmpty: true }, model + " allocation before first read");

        var step = Get("Step");
        var moved = step.Evaluate(frame, Ref(7), Int(10));
        Require(moved.ReturnValue == Int(11) && moved.Effects.All(e => e.External && e.Write) &&
            moved.Effects.Select(e => (e.Location, e.Value)).SequenceEqual(
                [(Element(7, 0), Int(10)), (Element(7, 1), Int(11)), (Element(7, 0), Int(11))]), model + " step order");
        var fault = step.Evaluate(frame, Ref(7), Int(int.MaxValue));
        Require(fault.Exception == nameof(OverflowException) && fault.Effects is [{ Write: true }] &&
            fault.After.Element(7, 0) == int.MaxValue && fault.After.Element(7, 1) == 17, model + " checked ++");
        var down = Get("Down");
        Require(down.Evaluate(frame, Int(int.MinValue)).Exception == nameof(OverflowException) &&
            down.Evaluate(frame, Int(0)).ReturnValue == Int(-1) &&
            Get("Wrap").Evaluate(frame, Int(int.MaxValue)).ReturnValue == Int(int.MinValue), model + " local bounds");
        var spin = Get("Spin").Evaluate(frame, [Ref(7)], new(WorkLimit: 100));
        Require(spin is { Outcome: HeapOutcome.Unknown, Reason: "Work limit", CycleStart: null, Effects.Length: > 1 },
            model + " unbounded loop");
    }

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }
}
