using System.Collections.Immutable;
using System.Diagnostics;
using Immutive.SemanticsAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using static Immutive.SemanticsAnalysis.HeapValue;

internal static class HeapBench
{
    internal static void Run()
    {
        const string input = """
            sealed class Box { public int Value; public Box Next; }
            static class Counter
            {
                static Box Ring(int n)
                {
                    Box root = new Box();
                    Box tail = root;
                    while (n > 1)
                    {
                        tail.Next = new Box();
                        tail = tail.Next;
                        n = n - 1;
                    }
                    tail.Next = root;
                    return root;
                }
                static int Step(Box a, Box b) { a.Value = checked(a.Value + 1); return b.Value; }
                static bool Allow(int x) => x < int.MaxValue - 1;
                static bool Low(int x) => x > 0 && (1 << x) < 0;
                static int Twice(Box a, Box b) { Step(a, b); return Step(a, b); }
            }
            """;
        var compilation = CSharpCompilation.Create("Heap", [CSharpSyntaxTree.ParseText(input)],
            [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var heap = new HeapState().Object(1, "Box").Field(1, "Value", Int(41));
        var domain = new HeapDomain(heap, [Ref(1), Ref(1)], HeapLocation.Field(1, "Value"));
        var session = new AnalysisSession(compilation);
        var summary = session.AnalyzeHeap("Counter.Twice");
        if (!summary.Complete || session.Computed != 2) throw new Exception(summary.Reason);
        Console.WriteLine("phase\tp50_us\tp95_us\tthread_B_per_query");
        Measure("new-session", 1, () =>
            new AnalysisSession(compilation).AnalyzeHeap("Counter.Twice").Complete);
        Measure("cached-summary", 1000, () => ReferenceEquals(summary, session.AnalyzeHeap("Counter.Twice")));
        Measure("point", 100, () => summary.Evaluate(heap, Ref(1), Ref(1)).ReturnValue == Int(43));
        Measure("condition", 10, () => summary.InferPrecondition(HeapProperty.NoException, domain).Count == 4294967294);
        foreach (var name in new[] { "Allow", "Low" })
        {
            var filter = new HeapInputFilter(session.AnalyzePredicate($"Counter.{name}(int)"));
            var probe = summary.InferPrecondition(HeapProperty.NoException, domain, filter: filter);
            ulong count = name == "Allow" ? 4294967294UL : 67108863UL;
            var expected = name == "Allow" ? Verdict.Proved : Verdict.Refuted;
            Console.Error.WriteLine($"filter-{name} default: {probe.Reason ?? "complete"}, work={probe.Work}");
            Measure($"filter-{name}", 10, () =>
            {
                var check = summary.InferPrecondition(HeapProperty.NoException, domain, filter: filter);
                return check.Count == count && check.Verdict == expected;
            });
        }
        var boxes = heap;
        for (int i = 2; i <= 64; i++) boxes = boxes.Object(i, "Box").Field(i, "Value", Int(41));
        foreach (int count in new[] { 1, 4, 16, 64 })
        {
            var inputs = new HeapAlternatives(boxes, [.. Enumerable.Range(1, count)
                .Select(i => ImmutableArray.Create(Ref(i), Ref(1)))]);
            Measure($"points-{count}", Math.Max(1, 64 / count), () =>
            {
                var join = summary.EvaluateAlternatives(inputs);
                return join.Complete && join.PostValues(domain.Variable)?.Count == (count == 1 ? 1 : 2);
            });
            Measure($"conditions-{count}", Math.Max(1, 8 / count), () =>
            {
                var q = summary.InferPrecondition(HeapProperty.NoException, inputs, domain.Variable);
                return q.Complete && q.All.Count == 4294967294 &&
                    q.Any.Count == (count == 1 ? 4294967294UL : 4294967296UL);
            });
            // Reverse the arguments. Every tuple now updates the symbolic field.
            var active = new HeapAlternatives(boxes, [.. Enumerable.Range(1, count)
                .Select(i => ImmutableArray.Create(Ref(1), Ref(i)))]);
            var larger = new AnalysisOptions(WorkLimit: 500_000);
            var baseline = summary.InferPrecondition(HeapProperty.NoException, active, domain.Variable);
            Console.Error.WriteLine($"active-{count} default: {baseline.Reason ?? "complete"}, work={baseline.Work}");
            Measure($"active-{count}", Math.Max(1, 8 / count), () =>
            {
                var q = summary.InferPrecondition(HeapProperty.NoException, active, domain.Variable, larger);
                return q.Complete && q.All.Count == 4294967294 && q.Any.Count == q.All.Count;
            });
        }
        ReadChains();
        var ring = session.AnalyzeHeap("Counter.Ring");
        var empty = new HeapState();
        foreach (int size in new[] { 1, 8, 64, 512 })
        {
            HeapValue[] arguments = [Int(size)];
            var probe = ring.CompareAt(ring, empty, arguments, Observe.Return);
            Console.Error.WriteLine($"ring-{size} default: {probe.Reason ?? "complete"}, work={probe.Work}");
            Measure($"ring-{size}", Math.Max(1, 32 / size), () =>
            {
                var result = ring.CompareAt(ring, empty, arguments, Observe.Return);
                return result.Verdict == Verdict.Proved && result.FreshMapping.Count == size;
            });
        }
    }

    // A small call graph represents a long chain. Measure the query only.
    private static void ReadChains()
    {
        string source = "public sealed class Node { public Node Next; public static Node F0(Node x) => x.Next; " +
            string.Join(" ", Enumerable.Range(1, 11).Select(i =>
                $"public static Node F{i}(Node x) => F{i - 1}(F{i - 1}(x));")) + "}";
        var session = new AnalysisSession(CSharpCompilation.Create("Read", [CSharpSyntaxTree.ParseText(source)],
            [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)));
        foreach (int power in new[] { 1, 5, 7, 9, 10, 11 })
        {
            int count = 1 << power;
            var method = session.AnalyzeHeap($"Node.F{power}");
            var probe = method.AnalyzeReadPaths();
            Console.Error.WriteLine($"path-{count} default: {probe.Reason ?? "complete"}, work={probe.Work}");
            var more = new AnalysisOptions(WorkLimit: 10_000_000);
            Measure($"path-{count}", Math.Max(1, 64 / count), () =>
            {
                var result = method.AnalyzeReadPaths(more);
                return result.Complete && result.Reads.Length == count &&
                    result.Conditions.Length == count && result.ReturnPath.Fields.Count == count;
            });
        }
    }

    private static void Measure(string name, int batch, Func<bool> query)
    {
        var samples = new double[21];
        for (int i = 0; i < 3; i++) Check();
        long initial = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < samples.Length; i++)
        {
            long start = Stopwatch.GetTimestamp();
            for (int j = 0; j < batch; j++) Check();
            samples[i] = Stopwatch.GetElapsedTime(start).TotalMicroseconds / batch;
        }
        long size = (GC.GetAllocatedBytesForCurrentThread() - initial) / (samples.Length * batch);
        Array.Sort(samples);
        Console.WriteLine($"{name}\t{samples[10]:F2}\t{samples[19]:F2}\t{size}");

        void Check()
        {
            if (!query()) throw new Exception(name);
        }
    }
}
