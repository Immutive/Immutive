using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using Immutive.SemanticsAnalysis;
using Microsoft.CodeAnalysis;
using static Immutive.SemanticsAnalysis.StorageAccess;
using static Immutive.SemanticsAnalysis.StorageInput;
using static Immutive.SemanticsAnalysis.Verdict;

internal static class StorageResultChecks
{
    internal static void Run()
    {
        var deep = "Pair" + string.Concat(Enumerable.Repeat("[]", 40));
        string source = $$"""
            using System.Collections.Generic;
            struct Pair { public int X, Y; }
            class Probe
            {
                int n;
                Pair pair;
                static Pair[,] matrix;
                static int[] simple;
                Dictionary<string, Pair?[,]>[] records;
                Pair Value() => pair;
                static Pair[,] Grid() => matrix;
                Dictionary<string, Pair?[,]>[] Nested(int[] a, int i, object o) => records;
                int? Pick(int[] a, int i) => a[i];
                Pair Store(int x) { n = x; throw null; }
                nint Native() { n = 1; throw null; }
                nuint NativeUnsigned() { n = 1; throw null; }
                static int[] Simple() => simple;
                int Existing(string s, Probe p) => n;
                Pair StructArg(Pair p) => pair;
                Pair ClosedArg(List<int> l) => pair;
                Pair ArrayArg(object[] a) => pair;
                Pair MatrixArg(int[,] a) => pair;
                Pair RefArg(ref int a) => pair;
                Pair NativeArg(nint value) => pair;
                ref Pair ByrefResult() { n = 1; return ref pair; }
                Pair NullReceiver(Probe p) => p.pair;
                Pair? ThrowsFirst(int x) => 1 / x > 0 ? pair : null;
                {{deep}} TooDeep() { n = 1; throw null; }
            }
            """;
        foreach (var level in new[] { OptimizationLevel.Debug, OptimizationLevel.Release })
        {
            var image = StorageInputs.Emit(source, level);
            using var pe = new PEReader(new MemoryStream(image));
            var md = pe.GetMetadataReader();
            var session = new AnalysisSession(implementation: image);
            var methods = md.MethodDefinitions.ToDictionary(h => md.GetString(md.GetMethodDefinition(h).Name));
            var owner = md.GetMethodDefinition(methods["Value"]).GetDeclaringType();
            int receiver = MetadataTokens.GetToken(owner);
            StorageEffectSummary Subject(string name) =>
                session.AnalyzeStorageAbsence(MetadataTokens.GetToken(methods[name]), new(2000));

            void Expect(string name, StorageAccess access, int[] path, StorageInput[] inputs,
                string? field, int? self, bool simple = false)
            {
                var method = md.GetMethodDefinition(methods[name]);
                int charge = simple ? inputs.Length + 1 : md.GetBlobReader(method.Signature).Length;
                int cost = 1 + charge + 2 * path.Length + inputs.Length;
                var subject = Subject(name);
                var before = (subject.NoRead, subject.NoWrite);
                var shortfall = subject.CheckFirstAccess(new(cost - 1));
                if (shortfall is not { Witness: null, Reason: "Work limit" } ||
                    (shortfall.NoRead, shortfall.NoWrite) != before)
                    throw new Exception($"Check the last unit of work for {name} ({shortfall.Reason})");
                var actual = subject.CheckFirstAccess(new(cost));
                int? token = field == null ? null : MetadataTokens.GetToken(md.GetTypeDefinition(owner)
                    .GetFields().Single(h => md.GetString(md.GetFieldDefinition(h).Name) == field));
                if (actual.Work != cost || actual.Witness is not { } w ||
                    w.Site != new StorageSite(subject.DefinitionToken, path[^1], access) ||
                    !w.InstructionOffsets.SequenceEqual(path) || w.ReceiverType != self || w.FieldToken != token ||
                    !w.Arguments.SequenceEqual(inputs) || w.Version != subject.Version ||
                    (w.ArrayParameter, w.ElementIndex) != (field == null ? ((int?)0, (int?)0) : (null, null)) ||
                    (actual.NoRead, actual.NoWrite) != (access == Read ? (Refuted, before.NoWrite) : (before.NoRead, Refuted)) ||
                    (subject.NoRead, subject.NoWrite) != before)
                    throw new Exception($"Check {name} under {level} at work {cost}: {actual.Reason}");
            }
            Expect("Simple", Read, [0], [], "simple", null, simple: true);
            Expect("Existing", Read, [0, 1], [Null, Null], "n", receiver, simple: true);
            Expect("Value", Read, [0, 1], [], "pair", receiver);
            Expect("Grid", Read, [0], [], "matrix", null);
            Expect("Nested", Read, [0, 1], [SingleElementArray, Zero, Null], "records", receiver);
            Expect("Pick", Read, [0, 1, 2], [SingleElementArray, Zero], null, receiver);
            int[] store = level == OptimizationLevel.Debug ? [0, 1, 2, 3] : [0, 1, 2];
            Expect("Store", Write, store, [Zero], "n", receiver);
            Expect("Native", Write, store, [], "n", receiver);
            Expect("NativeUnsigned", Write, store, [], "n", receiver);

            Expect("StructArg", Read, [0, 1], [DefaultValue], "pair", receiver);
            foreach (var name in new[] { "ClosedArg", "ArrayArg", "MatrixArg" })
                Expect(name, Read, [0, 1], [Null], "pair", receiver);
            Expect("NativeArg", Read, [0, 1], [Zero], "pair", receiver);

            foreach (var name in new[] { "RefArg", "ByrefResult", "NullReceiver", "ThrowsFirst", "TooDeep" })
            {
                var subject = Subject(name);
                var check = subject.CheckFirstAccess(new(2000));
                if (!subject.Complete || check.Reason == null || check.Witness != null ||
                    name == "ByrefResult" && check.Work != 2 ||
                    (check.NoRead, check.NoWrite) != (subject.NoRead, subject.NoWrite))
                    throw new Exception($"Unexpected evidence for {name} under {level}");
            }
        }
    }
}
