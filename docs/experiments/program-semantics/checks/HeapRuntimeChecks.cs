using System.Security.Cryptography;
using Immutive.SemanticsAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using static Immutive.SemanticsAnalysis.HeapValue;

internal static class HeapRuntimeChecks
{
    private const string Library = """
        namespace Graph {
            public abstract class Node { protected Node link; public Node Parent => link; }
            public abstract class Bridge : Node { }
            public sealed class Remote : Node { }
        }
        """;
    private const string Caller = """
        namespace Tree;
        abstract class Local : Graph.Node { internal new Local Parent => (Local)base.Parent; }
        class Leaf : Local { internal static Local Read(Leaf x) => x.Parent; }
        sealed class Child : Leaf { }
        sealed class Other : Graph.Bridge { }
        static class Ready { static Ready() { } internal static Local Read(Leaf x) => Leaf.Read(x); }
        """;
    private const string Leaf = "Tree.Leaf", Child = "Tree.Child", Other = "Tree.Other";
    private const string Read = "Tree.Leaf.Read(Tree.Leaf)", Ready = "Tree.Ready.Read(Tree.Leaf)";
    private const string Getter = "Tree.Local.get_Parent(this Tree.Local)", Link = "Graph.Node.link";
    private static readonly HeapState Input = new HeapState().Object(1, Leaf).Object(2, Child).Object(3, Other)
        .Object(4, "Absent").Field(2, Link, Ref(2));

    private static HeapResult Parent(HeapSummary s, int id) => s.Evaluate(Input.Field(1, Link, Ref(id)), Ref(1));

    internal static void Run()
    {
        foreach (var level in new[] { OptimizationLevel.Debug, OptimizationLevel.Release })
        {
            byte[] library = Emit(Library, level);
            byte[] caller = Emit(Caller, level, library);
            var session = new AnalysisSession(implementation: caller, heapDependency: library);
            Func<string, CancellationToken, HeapSummary> analyze = session.AnalyzeHeap;
            var empty = analyze(Read, default);
            Require(ReferenceEquals(empty, session.AnalyzeHeap(Read, default)), "original overload");
            var partial = session.AnalyzeHeap(Read, runtimeTypes: [Other]);
            var both = session.AnalyzeHeap(Read, runtimeTypes: [Child, Other]);
            var fault = Parent(partial, 3);
            Require(fault.Exception == nameof(InvalidCastException) && fault.Effects is [{ Write: false } read] &&
                read.Location == HeapLocation.Field(1, Link) && fault.ControlDependencies.Contains(read.Location),
                partial.Reason ?? "missing sibling fault");
            Require(Parent(empty, 3).Outcome == HeapOutcome.Unknown && Parent(partial, 2).Outcome == HeapOutcome.Unknown &&
                Parent(partial, 1).ReturnValue == Ref(1) && Parent(both, 2).ReturnValue == Ref(2) &&
                Parent(both, 4).Outcome == HeapOutcome.Unknown && both.Evaluate(Input, Ref(2)).ReturnValue == Ref(2) &&
                Parent(session.AnalyzeHeap(Read), 3).Outcome == HeapOutcome.Unknown, "class knowledge leaked or narrowed");
            Require(both.RuntimeReceiverType == null && both.Dependencies.Contains(
                new("Graph.Bridge", Version(library), EvidenceKind.ImplementationType)) &&
                new[] { Child, Other }.All(t => both.Dependencies.Contains(
                    new(t, Version(caller), EvidenceKind.ImplementationType))), "image evidence");

            var test = Input.Field(1, Link, Ref(2));
            Require(both.CompareAt(partial, test, [Ref(1)]).Verdict == Verdict.Unknown &&
                both.CompareAt(both, test, [Ref(1)]).Verdict == Verdict.Proved, "independent comparison evidence");
            var exact = session.AnalyzeHeapOn(Getter, Leaf, runtimeTypes: [Child, Other]);
            Require(exact.RuntimeReceiverType == Leaf && Parent(exact, 2).ReturnValue == Ref(2) &&
                Parent(exact, 3).Exception == nameof(InvalidCastException) &&
                exact.Evaluate(Input, Ref(2)).Outcome == HeapOutcome.Unknown &&
                Parent(session.AnalyzeHeapOn(Getter, Leaf), 2).Outcome == HeapOutcome.Unknown, "exact receiver");
            var open = session.AnalyzeHeap(Getter, runtimeTypes: [Leaf]);
            Require(Parent(open, 1).ReturnValue == Ref(1) && Parent(open, 2).Outcome == HeapOutcome.Unknown &&
                session.AnalyzeHeap(Getter).Evaluate(test, Ref(1)).Outcome == HeapOutcome.Unknown,
                "declaration evidence and exact receiver must remain separate");
            Unknown(session.AnalyzeHeapOn(Getter, Other, runtimeTypes: [Leaf]));
            foreach (string bad in new[] { "Absent", "Tree.Local", "Graph.Remote", "Tree.Ready" })
                Unknown(session.AnalyzeHeap(Read, runtimeTypes: [Child, bad]));
            var collision = Emit(Library + "namespace Tree { public sealed class Other : Graph.Bridge { } }", level);
            Unknown(session.Update(implementation: caller, heapDependency: collision).AnalyzeHeap(Read, runtimeTypes: [Other]));

            var closed = Emit(Library.Replace("public abstract class Bridge", "internal abstract class Bridge"), level);
            var hidden = session.Update(implementation: caller, heapDependency: closed);
            Unknown(hidden.AnalyzeHeap(Read, runtimeTypes: [Other]));
            Require(hidden.AnalyzeHeap(Read).Complete, "unrelated inaccessible type");

            var warm = session.AnalyzeHeapAfterInitialization(Ready, runtimeTypes: [Other]);
            Require(warm.RequiredInitialization?.TypeName == "Tree.Ready" &&
                Parent(warm, 3).Exception == nameof(InvalidCastException), warm.Reason ?? "initialized entry");
            var initialized = Emit(Library.Replace("Bridge : Node { }", "Bridge : Node { static Bridge() { } }"), level);
            foreach (var next in new[] { session.Update(implementation: caller, heapDependency: initialized),
                new AnalysisSession(implementation: caller, heapDependency: initialized) })
            {
                var collected = next.AnalyzeHeapAssumingInitializedTypes(Ready, runtimeTypes: [Other]);
                Require(collected.RequiredInitializations.SequenceEqual([
                    new TypeInitialization("Library, Version=0.0.0.0, Culture=neutral, PublicKeyToken=null",
                        "Graph.Bridge", Version(initialized)), warm.RequiredInitialization!]) &&
                    collected.AnalyzeEffects().RequiredInitializations.SequenceEqual(collected.RequiredInitializations) &&
                    collected.AnalyzeReadPaths().Dependencies.SequenceEqual(collected.Dependencies) &&
                    Parent(collected, 3).Exception == nameof(InvalidCastException) &&
                    next.AnalyzeHeapAssumingInitializedTypes(Ready).RequiredInitialization == warm.RequiredInitialization,
                    collected.Reason ?? "extra ancestor initialization");
                Unknown(next.AnalyzeHeapAfterInitialization(Ready, runtimeTypes: [Other]));
                Unknown(next.AnalyzeHeap(Read, runtimeTypes: [Other]));
                Require(Parent(next.AnalyzeHeap(Read), 1).ReturnValue == Ref(1), "unrelated initializer");
            }

            var changed = Emit(Caller.Replace("Other : Graph.Bridge", "Other : Local"), level, library);
            foreach (var next in new[] { session.Update(implementation: changed, heapDependency: library),
                new AnalysisSession(implementation: changed, heapDependency: library) })
            {
                var result = next.AnalyzeHeap(Read, runtimeTypes: [Other]);
                Require(Parent(result, 3).ReturnValue == Ref(3) && result.Dependencies.Contains(
                    new(Other, Version(changed), EvidenceKind.ImplementationType)), "stale ancestry");
            }
            Require(Parent(partial, 3).Exception == nameof(InvalidCastException), "old snapshot");
        }
        Budget();
        Console.WriteLine("Passed additional runtime class evidence, partial knowledge, receiver and premise isolation.");
    }

    private static void Budget()
    {
        var names = Enumerable.Range(0, 300).Select(i => "T" + i).ToArray();
        var code = "class Op { public static int Id(int x) => x; }" +
            string.Concat(names.Select(name => $"class {name} {{ }}"));
        var image = Emit(code, OptimizationLevel.Release);
        // A partial 302-row index must never be published, even for an early type.
        var small = new AnalysisSession(implementation: image, options: new(256));
        Unknown(small.AnalyzeHeap("Op.Id", runtimeTypes: ["T1"]));
        Unknown(small.AnalyzeHeap("Op.Id", runtimeTypes: ["T1"]));
        var session = new AnalysisSession(implementation: image, options: new(400));
        Require(session.AnalyzeHeap("Op.Id").Complete, "warm cache");
        Unknown(session.AnalyzeHeap("Op.Id", runtimeTypes: [.. names]));
        Require(session.AnalyzeHeap("Op.Id", runtimeTypes: ["T1"]).Evaluate(new(), Int(5)).ReturnValue == Int(5),
            "budget exhausted by prior request");
    }

    private static byte[] Emit(string text, OptimizationLevel level, byte[]? library = null)
    {
        var core = MetadataReference.CreateFromFile(typeof(object).Assembly.Location);
        var source = CSharpCompilation.Create(library == null ? "Library" : "Caller", [CSharpSyntaxTree.ParseText(text)],
            library == null ? [core] : [core, MetadataReference.CreateFromImage(library)],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: level, deterministic: true));
        using var stream = new MemoryStream();
        var result = source.Emit(stream);
        Require(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
        return stream.ToArray();
    }

    private static string Version(byte[] image) => Convert.ToHexStringLower(SHA256.HashData(image));

    private static void Unknown(HeapSummary s) => Require(s is { Complete: false, Reason.Length: > 0 } &&
        s.AnalyzeEffects().NoExternalRead == Verdict.Unknown, "unexpected class evidence for " + s.Method);

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }
}
