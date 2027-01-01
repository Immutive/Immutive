using System.Buffers.Binary;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using Immutive.SemanticsAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

internal static class HeapDispatchChecks
{
    private const string Box = "public struct Box<T> { }";
    private const string Override = "public override int Item => 3;";
    private const string Code = """
        public class Cell { }
        public abstract class B
        {
            public abstract int Item { get; }
            public virtual bool Good() => false;
            public virtual string Name => null;
            public virtual Cell Value => null;
            public virtual Box<Cell> Packed => default;
            public virtual int With(B x) => 1;
            protected virtual int Restricted() => 2;
        }
        public class M : B { public override int Item => 2; }
        public sealed class D : M
        {
            public override int Item => 3;
            public int Read() { return Item; }
            public int Nested() => Pair(Item);
            public int Argument() => With(this);
            public int Access() => Restricted();
            int Pair(int x) => x;
            public bool Flag() => Good();
            public string Text() => Name;
            public Cell Pick() => Value;
            public Box<Cell> Pack() => Packed;
            public int NonVirtual() => base.Item;
            public int Other(D x) => x.Item;
        }
        class Open : M { public int Read() => Item; }
        sealed class Cold : M { static Cold() { } public int Read() => Item; }
        class Shadow : M { public new virtual int Item => 4; }
        sealed class Hidden : Shadow { public int Read() => ((B)this).Item; }
        interface I { void F(); }
        sealed class Explicit : M, I { void I.F() { } public int Read() => Item; }
        class Sub : Cell { }
        sealed class Covariant : M
        {
            public override Sub Value => null;
            public Cell Read() => ((B)this).Value;
        }
        """;

    internal static void Run()
    {
        Unknown(new AnalysisSession(Compile(Box + Code, OptimizationLevel.Release)), "D.Read(this D)");
        foreach (var level in new[] { OptimizationLevel.Debug, OptimizationLevel.Release })
        {
            byte[] first = Emit(Box + Code, level);
            var session = new AnalysisSession(implementation: first);
            Check(session, first, "Read", "get_Item", "D", "int");
            Check(session, first, "Nested", "get_Item", "D", "int", receivers: 2);
            Check(session, first, "Flag", "Good", "B", "bool");
            Check(session, first, "Text", "get_Name", "B", "string");
            Check(session, first, "Pick", "get_Value", "B", "Cell");
            Check(session, first, "Pack", "get_Packed", "B", "Box`1[Cell]");
            // Argument and Nested both start 02 02 6F. Only Nested calls a parameterless slot.
            foreach (string key in new[] { "Open.Read(this Open)", "Cold.Read(this Cold)", "Hidden.Read(this Hidden)",
                "Explicit.Read(this Explicit)", "Covariant.Read(this Covariant)", "D.Other(this D,D)", "D.NonVirtual(this D)", "D.get_Item(this D)",
                "D.Argument(this D)", "D.Access(this D)" })
                Unknown(session, key);
            Unknown(new AnalysisSession(implementation: first, options: new(1)), "D.Read(this D)");

            // Removing D's override leaves M's inherited implementation in the original slot.
            var changed = Emit(Box + Code.Replace(Override, ""), level);
            foreach (var next in new[] { session.Update(implementation: changed), new AnalysisSession(implementation: changed) })
                Check(next, changed, "Read", "get_Item", "M", "int");
            Check(session, first, "Read", "get_Item", "D", "int");

            var library = Emit(Box, level, name: "Shapes");
            var client = Emit(Code, level, library);
            Unknown(new AnalysisSession(implementation: client), "D.Pack(this D)");
            var linked = new AnalysisSession(implementation: client, heapDependency: library);
            var packed = Check(linked, client, "Pack", "get_Packed", "B", "Box`1[Cell]");
            Require(packed.Dependencies.Any(d => d.Kind == EvidenceKind.ImplementationType &&
                d.Version == Version(library)), "lost the imported value type");
            var hidden = Emit("internal struct Box<T> { }", level, name: "Shapes");
            Unknown(linked.Update(implementation: client, heapDependency: hidden), "D.Pack(this D)");
        }
        Console.WriteLine("Passed first virtual call sites, slot identity, receiver shape and image replacement.");
    }

    private static HeapCallSite Check(AnalysisSession session, byte[] bytes, string entry, string slot,
        string owner, string type, int receivers = 1)
    {
        using var pe = new PEReader(new MemoryStream(bytes));
        var md = pe.GetMetadataReader();
        MethodDefinitionHandle Find(string name, string method)
        {
            var row = md.TypeDefinitions.Single(h => md.StringComparer.Equals(md.GetTypeDefinition(h).Name, name));
            return md.GetTypeDefinition(row).GetMethods().Single(h => md.StringComparer.Equals(md.GetMethodDefinition(h).Name, method));
        }

        // Read this fixture's prefix and MethodDef operand independently of the binder.
        var body = md.GetMethodDefinition(Find("D", entry));
        byte[] il = pe.GetMethodBody(body.RelativeVirtualAddress).GetILBytes()!;
        int start = il.TakeWhile(b => b == 0).Count(), call = start + receivers;
        int declaration = MetadataTokens.GetToken(Find("B", slot));
        int implementation = MetadataTokens.GetToken(Find(owner, slot));
        Require(il.Skip(start).Take(receivers).All(b => b == 0x02) && il[call] == 0x6f &&
            BinaryPrimitives.ReadInt32LittleEndian(il.AsSpan(call + 1)) == declaration, "unexpected IL for " + entry);
        string key = $"D.{entry}(this D)", target = $"{owner}.{slot}(this {owner})";
        var site = session.BindFirstVirtualCall(key);
        Require(site.Complete && site.Work > 0 && site.Method == key && site.ReceiverType == "D" &&
            site.Target == target && site.ResultType == type && site.DeclarationToken == declaration &&
            site.ImplementationToken == implementation && site.CallOffset == call && site.ContinuationOffset == call + 5,
            site.Reason ?? "wrong call site " + key);
        foreach (string method in new[] { key, $"B.{slot}(this B)", target })
            Require(site.Dependencies.Contains(new(method, Version(bytes), EvidenceKind.IL)), "missing evidence " + method);
        return site;
    }

    private static void Unknown(AnalysisSession session, string key) =>
        Require(session.BindFirstVirtualCall(key) is { Complete: false, Reason.Length: > 0 }, "unexpected binding " + key);

    private static CSharpCompilation Compile(string text, OptimizationLevel level, byte[]? library = null, string name = "Calls")
    {
        var core = MetadataReference.CreateFromFile(typeof(object).Assembly.Location);
        return CSharpCompilation.Create(name, [CSharpSyntaxTree.ParseText(text)],
            library == null ? [core] : [core, MetadataReference.CreateFromImage(library)],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: level, deterministic: true));
    }

    private static byte[] Emit(string text, OptimizationLevel level, byte[]? library = null, string name = "Calls")
    {
        using var stream = new MemoryStream();
        var result = Compile(text, level, library, name).Emit(stream);
        Require(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
        return stream.ToArray();
    }

    private static string Version(byte[] image) => Convert.ToHexStringLower(SHA256.HashData(image));

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }
}
