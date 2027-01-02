using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using Immutive.SemanticsAnalysis;
using Microsoft.CodeAnalysis;
using static Immutive.SemanticsAnalysis.StorageAccess;
using static Immutive.SemanticsAnalysis.StorageInput;
using static Immutive.SemanticsAnalysis.StorageReceiverKind;
using static Immutive.SemanticsAnalysis.Verdict;

internal static class StorageReceiverChecks
{
    internal static void Run()
    {
        const string source = """
            using System.Runtime.InteropServices;
            class Root
            {
                protected int n;
                protected static int saved;
                int Original() => n;
                static int OriginalStatic() => saved;
            }
            abstract class Middle : Root
            {
                int m;
                static int s;
                int AbstractOwner() => m;
                static int AbstractStatic() => s;
            }
            sealed class Leaf : Middle
            {
                new int n;
                new static int saved;
                int Hidden() => n;
                void Set(int x) { n = x; }
                static int Shared() => saved;
                int Inherited() => base.n;
                void SetInherited(int x) { base.n = x; }
                static int InheritedStatic() => Root.saved;
                int Other(Leaf p) => p.n + n;
                int GenericMethod<T>() => n;
            }
            struct Cell
            {
                class Box { public int n; }
                Box box;
                int n;
                static int saved;
                public Cell() => throw null;
                int Load() => n;
                int BeforeNull() => box.n;
                void Store(int x) { n = x; }
                static int Fetch() => saved;
                int? Indexed(int[] a, int i, object o) => a[i];
                int Second(int[] a, int[] b) => b[0];
                int ByValue(Cell c) => n;
                int ByRef(ref int i) => n;
                int Special => n;
                void ThrowsFirst(int d) { n = 1 / d; }
            }
            readonly struct Frozen { readonly int n; int FrozenRead() => n; }
            ref struct StackOnly { int n; int StackRead() => n; static int StackStatic(int[] a) => a.Length; }
            struct Open<T> { int OpenRead(int[] a) => a.Length; }
            class Generic<T> { }
            class Closed : Generic<int> { int n; int ClosedRead() => n; }
            interface Contract { int DefaultBody(int[] a) => a.Length; }
            class External : System.Exception { }
            class Indirect : External { int n; int ExternalRead() => n; }
            [ComImport, Guid("9E03DF85-B726-4718-92A5-C146DA07D3C0")] class Imported { }
            class Client : Imported { int n; int ImportedRead() => n; }
            [StructLayout(LayoutKind.Explicit)]
            struct Overlay { [FieldOffset(0)] int n; int OverlayRead() => n; }
            [StructLayout(LayoutKind.Explicit)]
            class Layout { [FieldOffset(0)] int n; }
            class Descendant : Layout { int k; int LayoutRead() => k; }
            """;
        foreach (var level in new[] { OptimizationLevel.Debug, OptimizationLevel.Release })
        {
            var bytes = StorageInputs.Emit(source, level);
            using var pe = new PEReader(new MemoryStream(bytes));
            var md = pe.GetMetadataReader();
            var session = new AnalysisSession(implementation: bytes);
            StorageEffectSummary Subject(string name) =>
                session.AnalyzeStorageAbsence(MetadataTokens.GetToken(md.MethodDefinitions.Single(h =>
                    md.StringComparer.Equals(md.GetMethodDefinition(h).Name, name))), new(2000));

            void Expect(string name, StorageReceiverKind? kind, StorageAccess access, int[] path,
                string? field, StorageInput[] inputs, int? classEdges = null)
            {
                var subject = Subject(name);
                var method = md.GetMethodDefinition((MethodDefinitionHandle)MetadataTokens.EntityHandle(subject.DefinitionToken));
                var owner = method.GetDeclaringType();
                int? receiver = kind == null ? null : MetadataTokens.GetToken(owner);
                int? token = field == null ? null : MetadataTokens.GetToken(md.GetTypeDefinition(owner)
                    .GetFields().Single(h => md.StringComparer.Equals(md.GetFieldDefinition(h).Name, field)));
                var site = new StorageSite(subject.DefinitionToken, path[^1], access);
                var before = (subject.NoRead, subject.NoWrite);
                int extra = classEdges ?? md.GetTypeDefinition(owner).GetCustomAttributes().Count;
                int signature = name is "Indexed" or "ByValue" ? md.GetBlobReader(method.Signature).Length : 1 + inputs.Length;
                int cost = 1 + extra + signature + 2 * path.Length + inputs.Length;
                var shortfall = subject.CheckFirstAccess(new(cost - 1));
                if (shortfall is not { Witness: null, Reason: "Work limit" } || shortfall.Work != cost ||
                    (shortfall.NoRead, shortfall.NoWrite) != before)
                    throw new Exception($"Receiver budget for {name} under {level} at {cost}: {shortfall.Reason}");
                var actual = subject.CheckFirstAccess(new(cost));
                if (!subject.Complete || !subject.PossibleSites.Contains(site) || !ReferenceEquals(actual.Subject, subject) ||
                    actual.Work != cost || actual.Reason != null || actual.Witness is not { } w ||
                    w.Version != subject.Version || w.Site != site || !w.InstructionOffsets.SequenceEqual(path) ||
                    w.Receiver?.Kind != kind || w.Receiver?.TypeToken != receiver || w.ReceiverType != receiver ||
                    w.FieldToken != token || !w.Arguments.SequenceEqual(inputs) ||
                    (w.ArrayParameter, w.ElementIndex) != (field == null ? ((int?)0, (int?)0) : (null, null)) ||
                    (actual.NoRead, actual.NoWrite) != (access == Read ? (Refuted, before.NoWrite) : (before.NoRead, Refuted)) ||
                    (subject.NoRead, subject.NoWrite) != before)
                    throw new Exception($"Receiver for {name} under {level} at {cost}: {actual.Reason}");
            }

            int[] write = level == OptimizationLevel.Debug ? [0, 1, 2, 3] : [0, 1, 2];
            Expect("Original", ExactObject, Read, [0, 1], "n", [], 0);
            Expect("OriginalStatic", null, Read, [0], "saved", [], 0);
            Expect("AbstractStatic", null, Read, [0], "s", [], 1);
            Expect("Hidden", ExactObject, Read, [0, 1], "n", [], 2);
            Expect("Set", ExactObject, Write, write, "n", [Zero], 2);
            Expect("Shared", null, Read, [0], "saved", [], 2);
            Expect("Load", LocalAddress, Read, [0, 1], "n", []);
            Expect("ByValue", LocalAddress, Read, [0, 1], "n", [DefaultValue]);
            Expect("BeforeNull", LocalAddress, Read, [0, 1], "box", []);
            Expect("Store", LocalAddress, Write, write, "n", [Zero]);
            Expect("Fetch", null, Read, [0], "saved", []);
            Expect("FrozenRead", LocalAddress, Read, [0, 1], "n", []);
            Expect("Indexed", LocalAddress, Read, [0, 1, 2], null, [SingleElementArray, Zero, Null]);

            foreach (var name in new[] { "AbstractOwner", "Inherited", "SetInherited", "InheritedStatic", "Other",
                "GenericMethod", "Second", "ByRef", "get_Special", "ThrowsFirst", "StackRead", "StackStatic",
                "OpenRead", "ClosedRead", "DefaultBody", "ExternalRead", "ImportedRead", "OverlayRead", "LayoutRead" })
            {
                var subject = Subject(name);
                var before = (subject.NoRead, subject.NoWrite);
                var result = subject.CheckFirstAccess(new(2000));
                if (!subject.Complete || subject.PossibleSites.IsEmpty || result.Witness != null ||
                    result.Reason is null or "Work limit" || (result.NoRead, result.NoWrite) != before ||
                    (subject.NoRead, subject.NoWrite) != before)
                    throw new Exception($"Unexpected receiver result for {name} under {level}: {result.Reason}");
            }
        }
    }
}
