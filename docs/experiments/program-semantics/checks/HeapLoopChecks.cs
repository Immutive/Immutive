using Immutive.SemanticsAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using static Immutive.SemanticsAnalysis.HeapValue;

internal static class HeapLoopChecks
{
    internal static void Run()
    {
        const string methods = """
            public static class Loop
            {
                public static int Shift(int[] a, int n) => a[0] >> n;
                public static int Fixed(int[] a) => a[0] >> 17;
                public static int Repeat(int[] a, int n)
                {
                    while (n > 0)
                    {
                        a[0] = checked(a[0] + 1);
                        n = n - 1;
                    }
                    return a[0];
                }
                public static void Forever(int[] a)
                {
                    while (a[0] >= 0) { }
                }
            }
            """;
        var compilation = CSharpCompilation.Create("Loop", [CSharpSyntaxTree.ParseText(methods)],
            [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Release));
        var source = new AnalysisSession(compilation);
        var input = new HeapState().Array(1, int.MinValue);
        var shift = source.AnalyzeHeap("Loop.Shift");
        foreach (var (count, expected) in new[] { (-1, -1), (31, -1), (32, int.MinValue), (33, -1073741824) })
            Require(shift.Evaluate(input, Ref(1), Int(count)).ReturnValue == Int(expected), "C# shift mask");

        using var stream = new MemoryStream();
        Require(compilation.Emit(stream).Success, "Compile loop examples");
        var image = stream.ToArray();
        foreach (var session in new[] { source, new AnalysisSession(implementation: image) })
        {
            var repeat = session.AnalyzeHeap("Loop.Repeat");
            var maximum = new HeapState().Array(1, int.MaxValue - 1);
            var result = repeat.Evaluate(maximum, Ref(1), Int(2));
            Require(result.Exception == nameof(OverflowException) && result.After.Element(1, 0) == int.MaxValue &&
                result.Effects is [{ Write: false }, { Write: true }, { Write: false }], "Loop fault prefix");
            var domain = new HeapDomain(input, [Ref(1), Int(2)], HeapLocation.Element(1, 0));
            var condition = repeat.InferPrecondition(HeapProperty.NoException, domain);
            Require(condition.Count == (1UL << 32) - 2 && !condition.Accepts(int.MaxValue) &&
                !condition.Accepts(int.MaxValue - 1), "Loop checked precondition");
            var uncertain = domain with { Variable = HeapLocation.Argument(1) };
            Require(repeat.InferPrecondition(HeapProperty.NoException, uncertain).Verdict == Verdict.Unknown,
                "Symbolic loop guard");
            var exhausted = session.AnalyzeHeap("Loop.Forever").Evaluate(maximum, [Ref(1)], new(WorkLimit: 100));
            Require(exhausted.Outcome == HeapOutcome.Unknown && exhausted.Reason == "Work limit" &&
                exhausted.Effects.Length > 1 && exhausted.CycleStart == null, "No divergence by exhaustion");
            Require(session.AnalyzeHeap("Loop.Fixed").Evaluate(input, Ref(1)).ReturnValue == Int(-16384),
                "Signed shift");
        }

        // Change just the immediate of the generated shr. C# would mask it
        // before emitting IL. A raw IL count of 32 has no portable result.
        ReadOnlySpan<byte> body = [0x02, 0x16, 0x94, 0x1f, 17, 0x63, 0x2a];
        int start = image.AsSpan().IndexOf(body);
        Require(start >= 0 && start == image.AsSpan().LastIndexOf(body), "Expected a unique constant shift");
        image[start + 4] = 32;
        var raw = new AnalysisSession(implementation: image).AnalyzeHeap("Loop.Fixed").Evaluate(input, Ref(1));
        Require(raw.Outcome == HeapOutcome.Unknown && raw.Reason!.Contains("shr count") &&
            raw.Effects.Length == 1, "Unspecified IL shift");
        Console.WriteLine("Passed heap loop updates, checked exits, signed shifts and unspecified shr count.");
    }

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }
}
