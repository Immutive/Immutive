using System.Security.Cryptography;
using Immutive.SemanticsAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using static Immutive.SemanticsAnalysis.HeapLocation;
using static Immutive.SemanticsAnalysis.HeapValue;

internal static class HeapImageChecks
{
    private const string Library = """
        [assembly: System.Reflection.AssemblyVersion("1.0.0.0")]
        namespace Graph
        {
            public abstract class Node
            {
                protected Node link;
                public Node Parent => link;
                public Node Read() => Parent;
            }
        }
        """;

    private const string Caller = """
        namespace Tree;
        abstract class Local : Graph.Node
        {
            internal new Local Parent => (Local)base.Parent;
        }
        sealed class Leaf : Local
        {
            internal new Local link;
            int marker;
            internal int Constant() => 1;
            internal Local Save(Other known) { marker = 7; return Parent; }
            internal Local Through(Leaf target) => (Local)target.Read();
        }
        sealed class Other : Graph.Node { }
        """;

    private const string Getter = "Tree.Local.get_Parent(this Tree.Local)";
    private const string Remote = "Graph.Node.get_Parent(this Graph.Node)";
    private const string Save = "Tree.Leaf.Save(this Tree.Leaf,Tree.Other)";
    private const string Through = "Tree.Leaf.Through(this Tree.Leaf,Tree.Leaf)";
    private const string Link = "Graph.Node.link";
    private static readonly HeapState Input = new HeapState().Object(1, "Tree.Leaf").Field(1, "marker", Int(0))
        .Field(1, "link", Null).Object(2, "Tree.Leaf").Field(2, Link, Ref(1)).Object(3, "Tree.Other");

    internal static void Run()
    {
        foreach (var level in new[] { OptimizationLevel.Debug, OptimizationLevel.Release })
        {
            byte[] library = Emit(Library, level);
            byte[] caller = Emit(Caller, level, library);
            var session = new AnalysisSession(implementation: caller, heapDependency: library);
            Check(session, caller, library);
            Replace(session, level, caller, library);
            Check(session, caller, library);
        }
        Console.WriteLine("Passed IL dependency identity, inherited reads, cast faults, visibility and image replacement.");
    }

    private static void Check(AnalysisSession session, byte[] caller, byte[] library)
    {
        var constant = session.AnalyzeHeap("Tree.Leaf.Constant(this Tree.Leaf)");
        Require(constant.Complete && constant.Dependencies.Contains(
            new("Graph.Node", Version(library), EvidenceKind.ImplementationType)) &&
            constant.Dependencies.Count(d => d.Kind == EvidenceKind.IL) == 1 &&
            constant.Evaluate(Input, Ref(1)).ReturnValue == Int(1), "base type without imported call");
        var save = session.AnalyzeHeap(Save);
        Require(save.Complete && save.Model == HeapModel.ImplementationIL, save.Reason ?? Save);
        foreach (var key in new[] { Save, Getter, Remote })
            Require(save.Dependencies.Single(d => d.Kind == EvidenceKind.IL && d.Method == key).Version ==
                Version(key == Remote ? library : caller), "wrong image for " + key);

        var getter = session.AnalyzeHeapOn(Getter, "Tree.Leaf");
        var declaration = session.AnalyzeHeap(Getter);
        Require(declaration.Complete && declaration.Evaluate(Input.Field(1, Link, Null), Ref(1)).Outcome ==
            HeapOutcome.Unknown, "exact receiver must not leak to the declaration");
        Require(getter.AnalyzeEffects() is { Complete: true, NoExternalRead: Verdict.Unknown,
            NoExternalWrite: Verdict.Proved, NoEscape: Verdict.Proved } effects &&
            effects.PossibleExternalReads.Single().Method == Remote, getter.Reason ?? "remote effect");
        var location = Field(1, Link);
        foreach (var parent in new[] { Null, Ref(1), Ref(2) })
        {
            var r = getter.Evaluate(Input.Field(1, Link, parent), Ref(1));
            Require(r.Outcome == HeapOutcome.Returned && r.ReturnValue == parent &&
                r.ReturnDependencies.SequenceEqual([location]) && r.Effects is [{ Write: false } read] &&
                read.Location == location && read.Value == parent, r.Reason ?? "inherited field " + parent);
        }
        // Only Save's signature supplies the sibling's ancestry.
        var sibling = Input.Field(1, Link, Ref(3));
        var fault = save.Evaluate(sibling, Ref(1), Null);
        Require(fault.Exception == nameof(InvalidCastException) && fault.FaultSite != null &&
            fault.ControlDependencies.Contains(location) && fault.After.Int32Field(1, "marker") == 7 &&
            fault.Effects.Select(e => (e.Location, e.Write)).SequenceEqual([(Field(1, "marker"), true),
                (location, false)]), fault.Reason ?? "cast lost the preceding write or read");
        Require(getter.Evaluate(sibling, Ref(1)).Outcome == HeapOutcome.Unknown &&
            getter.Evaluate(Input, Ref(1)).Outcome == HeapOutcome.Unknown &&
            save.Evaluate(Input.Object(4, "Graph.Node").Field(1, Link, Ref(4)), Ref(1), Null).Outcome == HeapOutcome.Unknown,
            "insufficient class or field evidence");
        Require(getter.Evaluate(Input, Null) is { Exception: nameof(NullReferenceException), Effects.IsEmpty: true } &&
            getter.Evaluate(Input.Field(1, Link, Null), [Ref(1)], new(WorkLimit: 0)).Outcome == HeapOutcome.Unknown,
            "entry null or budget");
        Method(session);
    }

    private static void Method(AnalysisSession session)
    {
        var method = session.AnalyzeHeap(Through);
        var result = method.Evaluate(Input, Ref(1), Ref(2));
        Require(result.ReturnValue == Ref(1) && result.ReturnDependencies.SequenceEqual([Field(2, Link)]) &&
            method.Evaluate(Input, Ref(1), Null) is { Exception: nameof(NullReferenceException), Effects.IsEmpty: true },
            method.Reason ?? "nonvirtual callvirt on second receiver");
    }

    private static void Replace(AnalysisSession session, OptimizationLevel level, byte[] caller, byte[] library)
    {
        AnalysisSession Updated(byte[] image) => session.Update(implementation: caller, heapDependency: image);
        AnalysisSession Fresh(byte[] image) => new(implementation: caller, heapDependency: image);
        var changed = Emit(Library.Replace("Parent => link", "Parent => this"), level);
        var updated = Updated(changed);
        foreach (var next in new[] { updated, Fresh(changed) })
        {
            var save = next.AnalyzeHeap(Save);
            Require(save.Evaluate(Input.Field(1, Link, Ref(2)), Ref(1), Null).ReturnValue == Ref(1) &&
                save.AnalyzeEffects().NoExternalRead == Verdict.Proved &&
                save.Dependencies.Single(d => d.Method == Remote).Version == Version(changed), "stale callee");
        }
        Check(updated.Update(implementation: caller, heapDependency: library), caller, library);
        var edited = Emit(Caller.Replace("marker = 7", "marker = 8"), level, library);
        foreach (var next in new[] { session.Update(implementation: edited, heapDependency: library),
            new AnalysisSession(implementation: edited, heapDependency: library) })
        {
            var result = next.AnalyzeHeap(Save).Evaluate(Input.Field(1, Link, Ref(2)), Ref(1), Null);
            Require(result.ReturnValue == Ref(2) && result.After.Int32Field(1, "marker") == 8, "stale caller");
        }
        Unknown(session.Update(implementation: caller).AnalyzeHeap(Save), "removed dependency");
        Unknown(new AnalysisSession(implementation: caller).AnalyzeHeap(Save), "missing dependency");

        // Read can still reach its own internal getter. A warmed callee cannot authorize base.Parent.
        var hidden = Emit(Library.Replace("public Node Parent", "internal Node Parent"), level);
        Unknown(Updated(hidden).AnalyzeHeap(Save), "getter visibility changed");
        foreach (bool warm in new[] { false, true })
        {
            var next = Fresh(hidden);
            if (warm) Method(next);
            Unknown(next.AnalyzeHeap(Save), "inaccessible getter");
            Method(next);
        }

        var initialized = Emit(Library.Replace("protected Node link;", "static Node() { } protected Node link;"), level);
        var conditional = Updated(initialized);
        var premise = new TypeInitialization("GraphLibrary, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null",
            "Graph.Node", Version(initialized));
        Require(conditional.AnalyzeHeapAssumingInitializedTypes(Save).RequiredInitializations.SequenceEqual([premise]),
            "initializer belongs to the dependency");
        Unknown(conditional.AnalyzeHeap(Save), "lost initializer premise");
        Unknown(conditional.AnalyzeHeap("Tree.Leaf.Constant(this Tree.Leaf)"), "unrelated base initializer");
        var both = Emit(Caller.Replace("int marker;", "static Leaf() { } int marker;"), level, library);
        var two = session.Update(implementation: both, heapDependency: initialized);
        Unknown(two.AnalyzeHeapAfterInitialization(Save), "entry initialization only");
        Require(two.AnalyzeHeapAssumingInitializedTypes(Save).RequiredInitializations.SequenceEqual([premise,
            new TypeInitialization("Caller, Version=0.0.0.0, Culture=neutral, PublicKeyToken=null",
                "Tree.Leaf", Version(both))]), "both initialization premises");

        const string collision = "namespace Tree { public abstract class Local : Graph.Node { } }";
        foreach (var (why, bad) in new[] {
            ("name", Emit(Library, level, name: "Unrelated")),
            ("version", Emit(Library.Replace("1.0.0.0", "2.0.0.0"), level)),
            ("reference", Emit(Library, level, reference: true)),
            ("type visibility", Emit(Library.Replace("public abstract", "internal abstract"), level)),
            ("virtual", Emit(Library.Replace("public Node Parent", "public virtual Node Parent"), level)),
            ("return", Emit(Library.Replace("public Node Parent => link;", "public Other Parent => null;") +
                "namespace Graph { public sealed class Other : Node { } }", level)),
            ("undeclared alias", Emit(Library +
                "namespace Tree { public sealed class Leaf : Graph.Node { } }", level)),
            ("class identity", Emit(Library.Replace("protected Node link;", "protected Tree.Local link;") +
                collision, level)) })
            foreach (var next in new[] { Updated(bad), Fresh(bad) }) Unknown(next.AnalyzeHeap(Save), why);
    }

    private static byte[] Emit(string code, OptimizationLevel level, byte[]? library = null,
        string name = "GraphLibrary", bool reference = false)
    {
        var core = MetadataReference.CreateFromFile(typeof(object).Assembly.Location);
        var source = CSharpCompilation.Create(library == null ? name : "Caller", [CSharpSyntaxTree.ParseText(code)],
            library == null ? [core] : [core, MetadataReference.CreateFromImage(library)],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: level, deterministic: true));
        using var stream = new MemoryStream();
        var result = source.Emit(stream, options: new Microsoft.CodeAnalysis.Emit.EmitOptions(
            metadataOnly: reference, includePrivateMembers: !reference));
        Require(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
        return stream.ToArray();
    }

    private static string Version(byte[] image) => Convert.ToHexStringLower(SHA256.HashData(image));

    private static void Unknown(HeapSummary s, string reason) => Require(s is { Complete: false, Reason.Length: > 0 } &&
        s.AnalyzeEffects().NoExternalWrite == Verdict.Unknown, "unjustified binding " + reason);

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }
}
