using System.Security.Cryptography;
using Immutive.SemanticsAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using static Immutive.SemanticsAnalysis.HeapLocation;
using static Immutive.SemanticsAnalysis.HeapValue;

internal static class HeapInheritedChecks
{
    private const string Library = """
        namespace Graph;
        public abstract class Node
        {
            protected Node link;
            int mark;
            public Node Link => link;
            public int Touch(int n) { mark = n; return Link.mark; }
            public virtual Node Open => link;
            public static int Constant() => 1;
        }
        public abstract class Middle : Node { }
        """;
    private const string Client = """
        namespace Client;
        class Leaf : Graph.Middle
        {
            public new Leaf link;
            public new Leaf Link => link;
            public Graph.Node BaseLink() => base.Link;
        }
        sealed class Twig : Leaf { }
        sealed class Peer : Graph.Node { }
        class Unrelated { }
        """;
    private const string Link = "Graph.Node.get_Link(this Graph.Node)", Touch = "Graph.Node.Touch(this Graph.Node,int)";
    private const string Local = "Client.Leaf.get_Link(this Client.Leaf)", Call = "Client.Leaf.BaseLink(this Client.Leaf)";
    private const string Leaf = "Client.Leaf", Peer = "Client.Peer", Slot = "Graph.Node.link", Mark = "Graph.Node.mark";
    private static readonly HeapState Input = new HeapState().Object(1, Leaf).Object(2, Peer).Object(3, "Client.Twig")
        .Field(1, "link", Null).Field(1, Slot, Ref(2)).Field(1, Mark, Int(10))
        .Field(2, Slot, Ref(2)).Field(2, Mark, Int(20)).Field(3, Slot, Ref(3));

    internal static void Run()
    {
        foreach (var level in new[] { OptimizationLevel.Debug, OptimizationLevel.Release })
        {
            var library = Emit(Library, level);
            var primary = Emit(Client, level, library);
            var session = new AnalysisSession(implementation: primary, heapDependency: library);
            var limited = new AnalysisSession(implementation: primary, heapDependency: library, options: new(1));
            Unknown(limited.AnalyzeHeapOn(Link, Leaf));
            Unknown(limited.AnalyzeHeapOnAssumingInitializedTypes(Link, Leaf, runtimeTypes: [Peer]));
            Unknown(session.AnalyzeHeap(Link));
            var own = session.AnalyzeHeapOn(Local, Leaf);
            var inherited = session.AnalyzeHeapOn(Link, Leaf, runtimeTypes: [Peer, "Client.Twig"]);
            var paths = inherited.AnalyzeReadPaths();
            Require(inherited is { Complete: true, Method: Link, RuntimeReceiverType: Leaf, ResultType: "Graph.Node" } &&
                inherited.DefinitionToken.HasValue && inherited.DefinitionToken == own.DefinitionToken &&
                own.Evaluate(Input, Ref(1)).ReturnValue == Null &&
                inherited.Dependencies.Contains(new(Link, Version(library), EvidenceKind.IL)) &&
                inherited.Dependencies.Contains(new(Leaf, Version(primary), EvidenceKind.ImplementationType)) &&
                paths.Complete && paths.Reads is [{ Method: Link }] &&
                paths.ReturnPath.Fields.SequenceEqual([new("Graph.Node", "link")]),
                inherited.Reason ?? "same token, distinct declarations");
            var result = inherited.Evaluate(Input, Ref(1));
            Require(result.ReturnValue == Ref(2) && result.ReturnDependencies.SequenceEqual([Field(1, Slot)]) &&
                inherited.Evaluate(Input, Null) is { Exception: nameof(NullReferenceException), Effects.IsEmpty: true } &&
                inherited.Evaluate(Input, Ref(3)).Outcome == HeapOutcome.Unknown &&
                session.AnalyzeHeapOn(Link, Leaf).Evaluate(Input, Ref(1)).Outcome == HeapOutcome.Unknown &&
                session.AnalyzeHeapOn(Link, Peer).Evaluate(Input, Ref(2)).ReturnValue == Ref(2),
                "exact receiver or extra class evidence leaked");
            Unknown(session.AnalyzeHeap(Link));
            Unknown(session.AnalyzeHeapOn(Link, "Client.Unrelated", runtimeTypes: [Leaf]));
            Unknown(session.AnalyzeHeapOn("Client.Leaf.Touch(this Client.Leaf,int)", Leaf));
            Unknown(session.AnalyzeHeapOn("Graph.Node.get_Open(this Graph.Node)", Leaf));
            Unknown(session.AnalyzeHeapOn("Graph.Node.Constant()", Leaf));
            Unknown(session.Update(implementation: primary).AnalyzeHeapOn(Link, Leaf));
            var alias = Emit("""
                namespace Graph { public class Node { public Node Link => this; } }
                namespace Client { class Leaf : Graph.Middle { } }
                """, level, library);
            Unknown(session.Update(implementation: alias, heapDependency: library).AnalyzeHeapOn(Link, Leaf));

            var touch = session.AnalyzeHeapOn(Touch, Leaf, runtimeTypes: [Peer]);
            var self = touch.Evaluate(Input.Field(1, Slot, Ref(1)), Ref(1), Int(31));
            var fault = touch.Evaluate(Input.Field(1, Slot, Null), Ref(1), Int(31));
            Require(self.ReturnValue == Int(31) && self.ReturnDependencies.SequenceEqual([Argument(1)]) &&
                touch.Evaluate(Input, Ref(1), Int(31)).ReturnValue == Int(20) &&
                fault.Exception == nameof(NullReferenceException) && fault.After.Int32Field(1, Mark) == 31 &&
                fault.ControlDependencies.Contains(Field(1, Slot)) && fault.Effects.Select(e => (e.Location, e.Write))
                    .SequenceEqual([(Field(1, Mark), true), (Field(1, Slot), false)]), touch.Reason ?? "inherited call");

            var changed = Emit(Library.Replace("Link => link", "Link => this"), level);
            foreach (var next in new[] { session.Update(implementation: primary, heapDependency: changed),
                new AnalysisSession(implementation: primary, heapDependency: changed) })
            {
                var edited = next.AnalyzeHeapOn(Link, Leaf);
                Require(edited.Evaluate(Input, Ref(1)).ReturnValue == Ref(1) &&
                    edited.Dependencies.Contains(new(Link, Version(changed), EvidenceKind.IL)) &&
                    next.AnalyzeHeapOn(Touch, Leaf).Evaluate(Input, Ref(1), Int(31)).ReturnValue == Int(31) &&
                    inherited.Evaluate(Input, Ref(1)).ReturnValue == Ref(2), "stale inherited body");
            }
            Visibility(session, primary, level);
            Initialization(session, level);
        }
        Console.WriteLine("Passed inherited declarations, image identity, visibility and receiver premises.");
    }

    private static void Visibility(AnalysisSession session, byte[] primary, OptimizationLevel level)
    {
        var self = Input.Field(1, Slot, Ref(1));
        Require(session.AnalyzeHeap(Call).Evaluate(self, Ref(1)).ReturnValue == Ref(1), "public base call");
        var hidden = Emit(Library.Replace("public Node Link", "internal Node Link"), level);
        foreach (bool callFirst in new[] { false, true })
        {
            // Selecting a declaration is independent of accessibility at the caller's MemberRef.
            var next = callFirst ? new AnalysisSession(implementation: primary, heapDependency: hidden)
                : session.Update(implementation: primary, heapDependency: hidden);
            if (callFirst) Unknown(next.AnalyzeHeap(Call));
            Require(next.AnalyzeHeapOn(Link, Leaf).Evaluate(self, Ref(1)).ReturnValue == Ref(1),
                "direct selection of internal declaration");
            Unknown(next.AnalyzeHeap(Call));
            Unknown(next.AnalyzeHeap(Link));
        }
    }

    private static void Initialization(AnalysisSession session, OptimizationLevel level)
    {
        // Middle occurs only on the receiver chain. Router occurs only in the imported body.
        var library = Emit(Library.Replace("Middle : Node { }", "Middle : Node { static Middle() { } }")
            .Replace("Link => link", "Link => Router.Read(link)") +
            "static class Router { static Router() { } internal static Node Read(Node n) => n; }", level);
        var primary = Emit(Client.Replace("public new Leaf link;", "static Leaf() { } public new Leaf link;")
            .Replace("Peer : Graph.Node { }", "Peer : Graph.Node { static Peer() { } }"), level, library);
        var cold = session.Update(implementation: primary, heapDependency: library);
        var all = cold.AnalyzeHeapOnAssumingInitializedTypes(Link, Leaf, runtimeTypes: [Peer]);
        var middle = new TypeInitialization("Model, Version=0.0.0.0, Culture=neutral, PublicKeyToken=null",
            "Graph.Middle", Version(library));
        var router = middle with { TypeName = "Graph.Router" };
        var leaf = new TypeInitialization("Consumer, Version=0.0.0.0, Culture=neutral, PublicKeyToken=null",
            Leaf, Version(primary));
        var peer = leaf with { TypeName = Peer };
        Require(all.RequiredInitializations.SequenceEqual([leaf, peer, middle, router]) &&
            all.Evaluate(Input, Ref(1)).ReturnValue == Ref(2) &&
            cold.AnalyzeHeapOnAssumingInitializedTypes(Link, Peer).RequiredInitializations.SequenceEqual([peer, router]) &&
            cold.AnalyzeHeapOnAssumingInitializedTypes(Link, Leaf).RequiredInitializations.SequenceEqual([leaf, middle, router]) &&
            cold.AnalyzeHeapOnAssumingInitializedTypes(Local, Leaf).RequiredInitializations.SequenceEqual([leaf, middle]),
            all.Reason ?? "captured a sibling's prerequisites or dropped a receiver-only base");
        Unknown(cold.AnalyzeHeapOn(Link, Leaf));
        Unknown(cold.AnalyzeHeapAssumingInitializedTypes(Link));
    }

    private static byte[] Emit(string code, OptimizationLevel level, byte[]? library = null)
    {
        var core = MetadataReference.CreateFromFile(typeof(object).Assembly.Location);
        var compilation = CSharpCompilation.Create(library == null ? "Model" : "Consumer", [CSharpSyntaxTree.ParseText(code)],
            library == null ? [core] : [core, MetadataReference.CreateFromImage(library)],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: level, deterministic: true));
        using var stream = new MemoryStream();
        var result = compilation.Emit(stream);
        Require(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
        return stream.ToArray();
    }

    private static string Version(byte[] image) => Convert.ToHexStringLower(SHA256.HashData(image));

    private static void Unknown(HeapSummary s) =>
        Require(s is { Complete: false, Reason.Length: > 0 }, "unexpected binding " + s.Method);

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }
}
