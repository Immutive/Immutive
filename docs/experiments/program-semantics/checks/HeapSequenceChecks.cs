using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using Immutive.SemanticsAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

internal static class HeapSequenceChecks
{
    private const string Code = """
        public struct Stamp { static Stamp() { } }
        public struct Box<T> { static Box() { } }
        public class B
        {
            public virtual int Item => 1;
            public virtual Stamp Mark() => default;
        }
        public sealed class D : B
        {
            public override int Item => 2;
            public int Number() => 3;
            public D Self() => this;
            public void Stop() => throw new System.Exception();
            int slot;
            int Sum(int a, int b, int c, int d) => a + b + c + d;
            int Pair(int a, int b) => a + b;
            int Take(int a, Stamp b) => a;
            public int Read(int a, int b, int c, int d) => Sum(d, Item, Number(), Item);
            public int Other(D x) => Pair(Item, x.Item);
            public int Result() => Self().Item;
            public int Write() { slot = Item; return Number(); }
            public int Empty() { Stop(); return Item; }
            int Use(int a, Box<D> b) => a;
            Box<D> Bound() => default;
            public int Closed() => Use(Item, Bound());
            public int Timed() => Take(Item, Mark());
        }
        """;
    private const string Read = "D.Read(this D,int,int,int,int)", Timed = "D.Timed(this D)";

    internal static void Run()
    {
        foreach (var level in new[] { OptimizationLevel.Debug, OptimizationLevel.Release })
        {
            var image = Emit(Code, level);
            var session = new AnalysisSession(implementation: image);
            var first = session.BindCallSequence(Read, 1);
            Stack(first, ("D", 0, null), ("int", 4, null), ("int", null, 0));
            var original = session.BindCallSequence(Read, 3);
            Verify(original, image, "D");
            Unknown(session.BindCallSequence(Read, 4)); // Sum takes arguments.

            // A receiver of the correct type is insufficient. Even Self's result
            // must retain its origin as a call, independent of Self's body.
            const string result = "D.Result(this D)", other = "D.Other(this D,D)", write = "D.Write(this D)";
            Stack(session.BindCallSequence(result, 1), ("D", null, 0));
            foreach (var key in new[] { other, write })
                Stack(session.BindCallSequence(key, 1), ("D", 0, null), ("int", null, 0));
            foreach (var key in new[] { result, other, write }) Unknown(session.BindCallSequence(key, 2));

            // Stop always throws. Its hypothetical normal return pushes no value,
            // but the following call still has index 1 in the structural sequence.
            const string empty = "D.Empty(this D)";
            var stop = session.BindCallSequence(empty, 1);
            Stack(stop);
            Require(stop.Calls is [{ ResultType: "void", IsCallVirt: false }], "void call");
            var after = session.BindCallSequence(empty, 2);
            Stack(after, ("int", null, 1));
            Require(after.Calls is [{ IsCallVirt: false }, { IsCallVirt: true }], "structural continuation");
            Initialization(session, image, level);

            var limited = new AnalysisSession(implementation: image, options: new(checked((int)first.Work)));
            Unknown(limited.BindCallSequence(Read, 3));
            Stack(limited.BindCallSequence(Read, 1), ("D", 0, null), ("int", 4, null), ("int", null, 0));
            var changed = Emit(Code.Replace("public override int Item => 2;", ""), level);
            foreach (var next in new[] { session.Update(implementation: changed), new AnalysisSession(implementation: changed) })
                Verify(next.BindCallSequence(Read, 3), changed, "B");
            Verify(original, image, "D");
        }
        Console.WriteLine("Passed call sequence tokens, operand origins, void results and initialization boundaries.");
    }

    private static void Verify(HeapCallSequence sequence, byte[] image, string owner)
    {
        Stack(sequence, ("D", 0, null), ("int", 4, null), ("int", null, 0), ("int", null, 1), ("int", null, 2));
        using var pe = new PEReader(new MemoryStream(image));
        var md = pe.GetMetadataReader();
        MethodDefinitionHandle Method(string type, string name)
        {
            var row = md.TypeDefinitions.Single(h => md.StringComparer.Equals(md.GetTypeDefinition(h).Name, type));
            return md.GetTypeDefinition(row).GetMethods().Single(h => md.StringComparer.Equals(md.GetMethodDefinition(h).Name, name));
        }
        // In both builds, Read retains this and d below three independent results.
        var il = pe.GetMethodBody(md.GetMethodDefinition(Method("D", "Read")).RelativeVirtualAddress).GetILBytes()!;
        Require(il is [2, 14, 4, 2, 111, _, _, _, _, 2, 40, _, _, _, _, 2, 111, ..], "changed fixture prefix");
        int slot = MetadataTokens.GetToken(Method("B", "get_Item"));
        int implementation = MetadataTokens.GetToken(Method(owner, "get_Item"));
        int number = MetadataTokens.GetToken(Method("D", "Number"));
        Require(sequence.Calls.Select(c => (c.CallOffset, c.ContinuationOffset, c.DeclarationToken,
            c.ImplementationToken, c.ResultType, c.IsCallVirt)).SequenceEqual([
                (4, 9, slot, implementation, "int", true), (10, 15, number, number, "int", false),
                (16, 21, slot, implementation, "int", true)]), "wrong call offset, slot or implementation");
        foreach (var key in new[] { Read, "B.get_Item(this B)", "D.Number(this D)", $"{owner}.get_Item(this {owner})" })
            Require(sequence.Dependencies.Contains(new(key, Version(image), EvidenceKind.IL)), "lost evidence " + key);
    }

    private static void Initialization(AnalysisSession session, byte[] image, OptimizationLevel level)
    {
        // An assumption about the open Box<> cannot identify Box<D>'s initializer.
        Unknown(session.BindCallSequenceAssumingInitializedTypes("D.Closed(this D)", 2));
        var first = session.BindCallSequenceAssumingInitializedTypes(Timed, 1);
        Require(first.Complete && first.RequiredInitializations.IsEmpty, "later result type reached too early");
        Unknown(session.BindCallSequence(Timed, 2));
        var second = session.BindCallSequenceAssumingInitializedTypes(Timed, 2);
        Stack(second, ("D", 0, null), ("int", null, 0), ("Stamp", null, 1));
        var premise = new TypeInitialization("Sequences, Version=0.0.0.0, Culture=neutral, PublicKeyToken=null",
            "Stamp", Version(image));
        Require(second.RequiredInitializations.SequenceEqual([premise]) && second.Calls[1].ResultType == "Stamp" &&
            second.Dependencies.Contains(new("Stamp.cctor", premise.Version, EvidenceKind.AssumedInitialization)),
            "missing struct initialization evidence");
        Unknown(session.BindCallSequence(Timed, 2));
        Require(session.BindCallSequence(Timed, 1).Complete, "premise leaked into shorter prefix");
        var changed = Emit(Code.Replace("static Stamp() { }", ""), level);
        var unconditional = session.Update(implementation: changed).BindCallSequence(Timed, 2);
        Require(unconditional.Complete && unconditional.RequiredInitializations.IsEmpty &&
            unconditional.Calls[1].ResultType == "Stamp", unconditional.Reason ?? "stale struct premise");
    }

    private static void Stack(HeapCallSequence sequence, params (string, int?, int?)[] expected) =>
        Require(sequence.Complete && sequence.Work > 0 &&
            sequence.Stack.Select(s => (s.Type, s.Argument, s.CallIndex)).SequenceEqual(expected),
            sequence.Reason ?? "stack order or origin");

    private static void Unknown(HeapCallSequence sequence) => Require(sequence is
        { Complete: false, Reason.Length: > 0, Calls.IsEmpty: true, Stack.IsEmpty: true }, "partial sequence escaped");

    private static byte[] Emit(string code, OptimizationLevel level)
    {
        var source = CSharpCompilation.Create("Sequences", [CSharpSyntaxTree.ParseText(code)],
            [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: level, deterministic: true));
        using var stream = new MemoryStream();
        var result = source.Emit(stream);
        Require(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
        return stream.ToArray();
    }

    private static string Version(byte[] image) => Convert.ToHexStringLower(SHA256.HashData(image));

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }
}
