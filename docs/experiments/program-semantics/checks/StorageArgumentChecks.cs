using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using Immutive.SemanticsAnalysis;
using Microsoft.CodeAnalysis;
using static Immutive.SemanticsAnalysis.StorageAccess;
using static Immutive.SemanticsAnalysis.StorageInput;
using static Immutive.SemanticsAnalysis.Verdict;

internal static class StorageArgumentChecks
{
    internal static void Run()
    {
        var deep = "Ticket" + string.Concat(Enumerable.Repeat("[]", 40));
        string source = $$"""
            using System.Collections.Generic;
            struct Ticket { public Ticket() => throw null; }
            enum Mark : byte { One = 1 }
            enum Index { One = 1 }
            class Root { }
            class Probe : Root
            {
                int n;
                Ticket saved;
                int Simple(int[] a, string s, Probe p, int[] b) => a.Length;
                int Late(int[] a, string s, Probe p, int i, Ticket tail) => a[i];
                int? Mixed(int[] a, List<Ticket?> list, int i, Ticket? tail, int[] b) => a[i];
                void Save(Ticket value) { saved = value; throw null; }
                int Native(nint x, nuint y) => n;
                int At(int[] a, nint i) => a[i];
                int EnumAt(int[] a, Index i) => a[(int)i];
                int Span(System.ReadOnlySpan<Ticket> items) => n;
                int BeforeDefault(int? value) { count = value; throw null; }
                int? count;
                int Shapes(nint[] v, Ticket[][] rows, int[,] grid, Mark mark,
                    KeyValuePair<List<int>, Ticket?[]> pair, Dictionary<string, Ticket?[,]> map) => n;
                void Write(int[] a, Ticket value, int i) { a[i] = 1; }
                int NullVector(Ticket[] a) => a.Length + n;
                int Second(Ticket t, int[] a) => a[0] + n;
                int LateRef(Ticket t, ref int i) => n;
                int Typed(Ticket t, System.TypedReference r) => n;
                int Open<T>(List<T> list) => n;
                int TooDeep(string s, {{deep}} x) => n;
            }
            """;
        foreach (var level in new[] { OptimizationLevel.Debug, OptimizationLevel.Release })
        {
            var image = StorageInputs.Emit(source, level);
            using var pe = new PEReader(new MemoryStream(image));
            var md = pe.GetMetadataReader();
            var session = new AnalysisSession(implementation: image);
            var owner = md.TypeDefinitions.Single(h => md.StringComparer.Equals(md.GetTypeDefinition(h).Name, "Probe"));
            var type = md.GetTypeDefinition(owner);
            var methods = type.GetMethods().ToDictionary(h => md.GetString(md.GetMethodDefinition(h).Name));
            var receiver = new StorageReceiver(StorageReceiverKind.ExactObject, MetadataTokens.GetToken(owner));
            StorageEffectSummary Subject(string name) =>
                session.AnalyzeStorageAbsence(MetadataTokens.GetToken(methods[name]), new(2000));

            void Expect(string name, StorageAccess access, int[] path, StorageInput[] inputs,
                string? field = null, int? index = null, bool simple = false)
            {
                var subject = Subject(name);
                var before = (subject.NoRead, subject.NoWrite);
                var site = new StorageSite(subject.DefinitionToken, path[^1], access);
                int? token = field == null ? null : MetadataTokens.GetToken(type.GetFields()
                    .Single(h => md.StringComparer.Equals(md.GetFieldDefinition(h).Name, field)));
                int? array = field == null ? 0 : null;
                // One local base edge. Even a late extension pays for the signature exactly once.
                int signature = simple ? 1 + inputs.Length : md.GetBlobReader(md.GetMethodDefinition(methods[name]).Signature).Length;
                int cost = 1 + 1 + signature + 2 * path.Length + inputs.Length;
                var shortfall = subject.CheckFirstAccess(new(cost - 1));
                if (shortfall is not { Witness: null, Reason: "Work limit" } || shortfall.Work != cost ||
                    (shortfall.NoRead, shortfall.NoWrite) != before)
                    throw new Exception($"Argument budget for {name} under {level} at {cost}: {shortfall.Reason}");
                var result = subject.CheckFirstAccess(new(cost));
                if (!subject.Complete || !subject.PossibleSites.Contains(site) || result.Work != cost ||
                    result.Reason != null || result.Witness is not { } w || w.Site != site || w.Version != subject.Version ||
                    w.Receiver != receiver || !w.Arguments.SequenceEqual(inputs) || !w.InstructionOffsets.SequenceEqual(path) ||
                    (w.FieldToken, w.ArrayParameter, w.ElementIndex) != (token, array, index) ||
                    (result.NoRead, result.NoWrite) != (access == Read ? (Refuted, before.NoWrite) : (before.NoRead, Refuted)) ||
                    (subject.NoRead, subject.NoWrite) != before)
                    throw new Exception($"Arguments for {name} under {level} at {cost}: {result.Reason}");
            }

            Expect("Simple", Read, [0, 1], [SingleElementArray, Null, Null, Null], simple: true);
            // The index is IL argument 4 (ldarg.s), after the receiver and three explicit inputs.
            Expect("Late", Read, [0, 1, 3], [SingleElementArray, Null, Null, Zero, DefaultValue], index: 0);
            Expect("Mixed", Read, [0, 1, 2], [SingleElementArray, Null, Zero, DefaultValue, Null], index: 0);
            Expect("Native", Read, [0, 1], [Zero, Zero], "n");
            // This compiler converts nint before the index operation. Do not skip the conversion.
            if (Subject("At").CheckFirstAccess(new(2000)) is not { Witness: null, Reason: "Unresolved prefix at IL_0002: Conv_i8" })
                throw new Exception($"Unexpected conversion for At under {level}");
            Expect("Span", Read, [0, 1], [DefaultValue], "n");
            Expect("Shapes", Read, [0, 1], [Null, Null, Null, DefaultValue, DefaultValue, Null], "n");
            bool debug = level == OptimizationLevel.Debug;
            Expect("Save", Write, debug ? [0, 1, 2, 3] : [0, 1, 2], [DefaultValue], "saved");
            Expect("BeforeDefault", Write, debug ? [0, 1, 2, 3] : [0, 1, 2], [DefaultValue], "count");
            Expect("Write", Write, debug ? [0, 1, 2, 3, 4] : [0, 1, 2, 3], [SingleElementArray, DefaultValue, Zero], index: 0);

            // Reject the extension before descending if even one byte is unpaid.
            var deepSubject = Subject("TooDeep");
            int full = 2 + md.GetBlobReader(md.GetMethodDefinition(methods["TooDeep"]).Signature).Length;
            var shortBudget = deepSubject.CheckFirstAccess(new(full - 1));
            var paid = deepSubject.CheckFirstAccess(new(full));
            if (shortBudget is not { Witness: null, Reason: "Work limit" } || shortBudget.Work != full ||
                paid is not { Witness: null, Reason: "Signature type nesting limit" } || paid.Work != full)
                throw new Exception($"Signature prepayment under {level}: {shortBudget.Reason} / {paid.Reason}");

            foreach (var name in new[] { "NullVector", "Second", "EnumAt", "LateRef", "Typed", "Open", "TooDeep" })
            {
                var subject = Subject(name);
                var before = (subject.NoRead, subject.NoWrite);
                var result = subject.CheckFirstAccess(new(2000));
                if (!subject.Complete || subject.PossibleSites.IsEmpty || result.Witness != null ||
                    result.Reason is null or "Work limit" || (result.NoRead, result.NoWrite) != before ||
                    (subject.NoRead, subject.NoWrite) != before)
                    throw new Exception($"Unexpected argument result for {name} under {level}: {result.Reason}");
            }
        }
    }
}
