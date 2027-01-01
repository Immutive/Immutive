using System.Security.Cryptography;
using Immutive.SemanticsAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using static Immutive.SemanticsAnalysis.HeapValue;

internal static class HeapFriendChecks
{
    private const string Grant = """[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Visitor")]""";
    private const string Fake = """
        namespace System.Runtime.CompilerServices
        {
            public sealed class InternalsVisibleToAttribute : System.Attribute
            {
                public InternalsVisibleToAttribute(string name) { }
            }
        }
        """;
    private const string Library = """
        namespace Shared
        {
            public class Counter
            {
                int value;
                internal int Value => value;
                public int Read() => Value;
            }
            internal abstract class Root { }
            internal abstract class Hidden : Root { internal int Step() => 9; }
        }
        """;
    private const string Caller = """
        sealed class Client : Shared.Counter
        {
            internal int Direct() => Value;
            internal int Through() => Read();
        }
        sealed class Leaf : Shared.Hidden
        {
            internal int Constant() => 6;
            internal int Call() => Step();
        }
        """;
    private const string Direct = "Client.Direct(this Client)";
    private const string Through = "Client.Through(this Client)";
    private const string Constant = "Leaf.Constant(this Leaf)";
    private const string Call = "Leaf.Call(this Leaf)";
    private const string Getter = "Shared.Counter.get_Value(this Shared.Counter)";
    private const string Slot = "Shared.Counter.value";
    private static readonly MetadataReference Core = MetadataReference.CreateFromFile(typeof(object).Assembly.Location);
    private static readonly HeapState Input = new HeapState().Object(1, "Client").Field(1, Slot, Int(37))
        .Object(2, "Leaf");

    internal static void Run()
    {
        foreach (var level in new[] { OptimizationLevel.Debug, OptimizationLevel.Release })
        {
            var library = Emit(Grant + Library, level);
            var caller = Emit(Caller, level, library);
            var session = new AnalysisSession(implementation: caller, heapDependency: library);
            Allowed(session, library);
            foreach (var (reason, code) in new[] { ("absent", Library),
                ("wrong name", Grant.Replace("Visitor", "Other") + Library),
                ("named argument", Grant.Replace("\"Visitor\"", "\"Visitor\", AllInternalsVisible = true") + Library),
                ("local attribute", Grant + Library + Fake) })
            {
                var replacement = Emit(code, level);
                var updated = session.Update(implementation: caller, heapDependency: replacement);
                Denied(updated, reason);
                Denied(new(implementation: caller, heapDependency: replacement), reason, warm: true);
                Allowed(updated.Update(implementation: caller, heapDependency: library), library);
            }

            var hidden = Emit(Grant + Library.Replace("internal int Value", "private int Value"), level);
            var changed = session.Update(implementation: caller, heapDependency: hidden);
            Read(changed.AnalyzeHeap(Through));
            Unknown(changed.AnalyzeHeap(Direct), "private getter with grant");

            var initialized = Emit(Grant + Library.Replace("Root { }", "Root { static Root() { } }"), level);
            var conditional = session.Update(implementation: caller, heapDependency: initialized);
            var premise = new TypeInitialization("SharedLib, Version=0.0.0.0, Culture=neutral, PublicKeyToken=null",
                "Shared.Root", Version(initialized));
            foreach (var key in new[] { Constant, Call })
            {
                var summary = conditional.AnalyzeHeapAssumingInitializedTypes(key);
                Require(summary.Complete && summary.RequiredInitializations.SequenceEqual([premise]) &&
                    summary.Dependencies.Contains(new("Shared.Root.cctor", Version(initialized), EvidenceKind.AssumedInitialization)),
                    summary.Reason ?? "dependency-only internal base initializer");
                Unknown(conditional.AnalyzeHeap(key), "missing base initialization premise");
            }
            if (level == OptimizationLevel.Release) Signed(session, caller);
            Allowed(session, library);
        }
        Console.WriteLine("Passed IL friend type and member access, grant replacement and public key checks.");
    }

    private static void Signed(AnalysisSession unsigned, byte[] original)
    {
        // Public signing supplies different identities for metadata analysis only.
        var key = typeof(object).Assembly.GetName().GetPublicKey()!;
        var other = typeof(Console).Assembly.GetName().GetPublicKey()!;
        Require(key.Length > 8 && other.Length > 8 && !key.SequenceEqual(other), "distinct full framework keys");
        static string GrantTo(byte[] target) =>
            Grant.Replace("Visitor", "Visitor, PublicKey=" + Convert.ToHexStringLower(target)) + Library;
        var keyed = Emit(GrantTo(key), OptimizationLevel.Release);
        Denied(unsigned.Update(implementation: original, heapDependency: keyed), "unsigned caller of keyed grant");
        var first = Emit(GrantTo(key), OptimizationLevel.Release, key: key);
        var second = Emit(GrantTo(other), OptimizationLevel.Release, key: key);
        var caller = Emit(Caller, OptimizationLevel.Release, first, key);
        var changed = Emit(Caller, OptimizationLevel.Release, second, other);
        var session = new AnalysisSession(implementation: caller, heapDependency: first);
        Allowed(session, first);
        Denied(session.Update(implementation: changed, heapDependency: first), "changed caller key");
        Denied(session.Update(implementation: caller, heapDependency: second), "changed granted key");
        Allowed(session.Update(implementation: changed, heapDependency: second), second);
    }

    private static void Allowed(AnalysisSession session, byte[] library)
    {
        var direct = session.AnalyzeHeap(Direct);
        Read(direct);
        Require(direct.Dependencies.Contains(new(Getter, Version(library), EvidenceKind.IL)), "getter evidence");
        var constant = session.AnalyzeHeap(Constant);
        Require(constant.Evaluate(Input, Ref(2)).ReturnValue == Int(6) &&
            constant.Dependencies.Contains(new("Shared.Hidden", Version(library), EvidenceKind.ImplementationType)),
            constant.Reason ?? "internal type without imported call");
        var call = session.AnalyzeHeap(Call);
        Require(call.Evaluate(Input, Ref(2)).ReturnValue == Int(9), call.Reason ?? "internal method on internal type");
    }

    private static void Denied(AnalysisSession session, string reason, bool warm = false)
    {
        // The public wrapper can use its own internal getter. Caching it cannot grant access.
        if (warm) Read(session.AnalyzeHeap(Through));
        Unknown(session.AnalyzeHeap(Direct), reason + " getter");
        Unknown(session.AnalyzeHeap(Constant), reason + " type");
        if (!warm) Read(session.AnalyzeHeap(Through));
    }

    private static void Read(HeapSummary summary)
    {
        var result = summary.Evaluate(Input, Ref(1));
        Require(summary.Complete && result.ReturnValue == Int(37) &&
            result.ReturnDependencies.SequenceEqual([HeapLocation.Field(1, Slot)]) &&
            summary.AnalyzeEffects().PossibleExternalReads.Single().Method == Getter,
            summary.Reason ?? result.Reason ?? summary.Method);
    }

    private static byte[] Emit(string code, OptimizationLevel level, byte[]? library = null, byte[]? key = null)
    {
        var options = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: level, deterministic: true);
        if (key != null) options = options.WithCryptoPublicKey([.. key]).WithPublicSign(true);
        var source = CSharpCompilation.Create(library == null ? "SharedLib" : "Visitor", [CSharpSyntaxTree.ParseText(code)],
            library == null ? [Core] : [Core, MetadataReference.CreateFromImage(library)], options);
        using var stream = new MemoryStream();
        var result = source.Emit(stream);
        Require(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
        return stream.ToArray();
    }

    private static string Version(byte[] image) => Convert.ToHexStringLower(SHA256.HashData(image));

    private static void Unknown(HeapSummary summary, string reason) => Require(summary is { Complete: false, Reason.Length: > 0 } &&
        summary.AnalyzeEffects().NoExternalWrite == Verdict.Unknown, "unjustified friend access " + reason);

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }
}
