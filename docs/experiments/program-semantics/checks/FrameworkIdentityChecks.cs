using System.Buffers.Binary;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using Immutive.SemanticsAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using static Immutive.SemanticsAnalysis.HeapValue;

internal static class FrameworkIdentityChecks
{
    // The field names supply existing #Strings entries for the AssemblyRef tests.
    private const string Library = """
        [assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Visitor")]
        public class Box
        {
            private enum Kind { }
            Kind mscorlib;
            int fr;
            public int Read => (int)mscorlib;
            public static int[] Make() => new int[2];
            internal int Hidden => 7;
        }
        """;
    private const string Read = "Box.get_Read(this Box)";
    private const string Friend = "Client.Direct(this Client)";

    internal static void Run()
    {
        var original = Emit(Library);
        using var pe = new PEReader(new MemoryStream(original));
        var md = pe.GetMetadataReader();
        var reference = md.GetAssemblyReference(md.AssemblyReferences.Single());
        int start = pe.PEHeaders.MetadataStartOffset;
        int row = start + md.GetTableMetadataOffset(TableIndex.AssemblyRef);
        int blob = start + md.GetHeapMetadataOffset(HeapIndex.Blob) + MetadataTokens.GetHeapOffset(reference.PublicKeyOrToken);
        Require(md.GetTableRowSize(TableIndex.AssemblyRef) == 20 && original[blob] == 8 &&
            md.StringComparer.Equals(reference.Name, "System.Private.CoreLib"), "unexpected fixture layout");

        // ECMA-335 II.22.5, two-byte heap indexes. Edit one unsigned test image's
        // reference and its token blob in memory. Keep its own assembly identity.
        int FieldName(string name) => MetadataTokens.GetHeapOffset(md.FieldDefinitions.Select(h =>
            md.GetFieldDefinition(h).Name).Single(h => md.StringComparer.Equals(h, name)));
        byte[] Image(ushort major = 4, ushort revision = 0, uint flags = 0, bool culture = false,
            bool wrongName = false, bool wrongToken = false)
        {
            var bytes = (byte[])original.Clone();
            BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(row), major | ((ulong)revision << 48));
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(row + 8), flags);
            if (!wrongName) BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(row + 14), checked((ushort)FieldName("mscorlib")));
            if (culture) BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(row + 16), checked((ushort)FieldName("fr")));
            if (!wrongToken) Convert.FromHexString("b77a5c561934e089").CopyTo(bytes, blob + 1);
            return bytes;
        }

        var framework = Image();
        var session = new AnalysisSession(implementation: framework);
        var getter = session.AnalyzeHeap(Read);
        Require(getter.Evaluate(new HeapState().Object(1, "Box").Field(1, "mscorlib", Int(19)), Ref(1))
            .ReturnValue == Int(19), getter.Reason ?? "Object and Enum");
        var array = session.AnalyzeHeap("Box.Make").Evaluate(new());
        Require(array.Allocated is [var id] && array.ReturnValue == Ref(id) && array.After.Length(id) == 2,
            array.Reason ?? "Int32 array");
        foreach (var (reason, bad) in new[] { ("major", Image(major: 2)), ("revision", Image(revision: 1)),
            ("flags", Image(flags: 0x4000)), ("retargetable", Image(flags: 0x100)), ("culture", Image(culture: true)),
            ("name", Image(wrongName: true)), ("token", Image(wrongToken: true)) })
            Require(session.Update(implementation: bad).AnalyzeHeap(Read) is { Complete: false, Reason.Length: > 0 },
                "accepted framework reference with changed " + reason);

        var caller = Emit("class Client : Box { public int Direct() => Hidden; }", original);
        var allowed = new AnalysisSession(implementation: caller, heapDependency: original);
        Require(allowed.AnalyzeHeap(Friend).Complete &&
            !allowed.Update(implementation: caller, heapDependency: framework).AnalyzeHeap(Friend).Complete,
            "framework scope must exclude InternalsVisibleToAttribute");
        Console.WriteLine("Passed framework type references, identity changes and friend boundary.");
    }

    private static byte[] Emit(string text, byte[]? library = null)
    {
        var core = MetadataReference.CreateFromFile(typeof(object).Assembly.Location);
        var source = CSharpCompilation.Create(library == null ? "Library" : "Visitor", [CSharpSyntaxTree.ParseText(text)],
            library == null ? [core] : [core, MetadataReference.CreateFromImage(library)],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Release));
        using var stream = new MemoryStream();
        var result = source.Emit(stream);
        Require(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
        return stream.ToArray();
    }

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }
}
