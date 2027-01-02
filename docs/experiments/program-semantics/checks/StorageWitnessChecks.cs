using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using Immutive.SemanticsAnalysis;
using Microsoft.CodeAnalysis;
using static Immutive.SemanticsAnalysis.StorageAccess;
using static Immutive.SemanticsAnalysis.Verdict;

internal static class StorageWitnessChecks
{
    internal static void Run()
    {
        const string source = """
            class Probe
            {
                int n;
                static int saved;
                int Load() => n;
                void Store(int value) => n = value;
                int Ignore(string text) => n;
                static int Fetch() => saved;
                static void Save() => saved = 0;
                static int Length(int[] a) => a.Length;
                static int At(int[] a) => a[0];
                static void Set(int[] a) => a[0] = 1;
                static void BadStore(int[] a) => a[1] = 0;
                int Indexed(int[] a, int i, object unused) => a[i];
                static void PastEnd(int[] a) => a[a.Length] = 1;
                void BeforeThrow() { n = 0; throw null; }
                void BeforeGap() { n = 0; Gap(); }
                public virtual int Gap() => n;
                void AfterGap() => n = Gap();
                void AfterDivision(int x) => n = 1 / x;
                static int ViaCall() => Fetch();
                static int NullReceiver(Probe p) => p.n;
                static int OutOfRange(int[] a) => a[1];
                static int Second(int[] a, int[] b) => b[0];
                static void ReferenceArray(object[] a) => a[0] = null;
                int Branch(int x) => x != 0 ? n : 0;
                int Generic<T>() => n;
                static int Identity(int x) => x;
            }
            class Holder<T> { public int Number; public void GenericOwner() => Number = 0; }
            """;
        var bytes = StorageInputs.Emit(source, OptimizationLevel.Release);
        var session = new AnalysisSession(implementation: bytes);
        using var pe = new PEReader(new MemoryStream(bytes));
        var md = pe.GetMetadataReader();
        var probe = md.TypeDefinitions.Single(h => md.GetString(md.GetTypeDefinition(h).Name) == "Probe");
        StorageEffectSummary Analyze(string name)
        {
            var method = md.MethodDefinitions.Single(h => md.GetString(md.GetMethodDefinition(h).Name) == name);
            return session.AnalyzeStorageEffects(MetadataTokens.GetToken(method), new(2000));
        }

        // Expected instruction starts through the first successful operation in Release IL.
        void Expect(string name, StorageAccess access, int[] offsets, string? field = null,
            bool instance = false, int? array = null, int? index = null, Verdict other = Proved)
        {
            var subject = Analyze(name);
            var original = access == Read ? (Unknown, other) : (other, Unknown);
            var result = subject.CheckFirstAccess(new(150));
            var site = new StorageSite(subject.DefinitionToken, offsets[^1], access);
            int? receiver = instance ? MetadataTokens.GetToken(probe) : null;
            StorageInput[] inputs = name switch
            {
                "Store" => [StorageInput.Zero],
                "Ignore" => [StorageInput.Null],
                "Indexed" => [StorageInput.SingleElementArray, StorageInput.Zero, StorageInput.Null],
                _ when array != null => [StorageInput.SingleElementArray],
                _ => []
            };
            int? token = field == null ? null : MetadataTokens.GetToken(md.GetTypeDefinition(probe)
                .GetFields().Single(h => md.GetString(md.GetFieldDefinition(h).Name) == field));
            if (!subject.Complete || !subject.PossibleSites.Contains(site) ||
                !ReferenceEquals(result.Subject, subject) || result.Work is <= 0 or > 150 ||
                (subject.NoRead, subject.NoWrite) != original ||
                result.NoRead != (access == Read ? Refuted : other) ||
                result.NoWrite != (access == Write ? Refuted : other) ||
                result.Witness is not { } w || w.Site != site || w.Version != subject.Version ||
                !w.InstructionOffsets.SequenceEqual(offsets) || w.ReceiverType != receiver || !w.Arguments.SequenceEqual(inputs) ||
                w.FieldToken != token || w.ArrayParameter != array || w.ElementIndex != index)
                throw new Exception($"First access in {name} expected at {site}, got {result.Witness?.Site} ({result.Reason})");
        }

        Expect("Load", Read, [0, 1], "n", instance: true);
        Expect("Store", Write, [0, 1, 2], "n", instance: true);
        Expect("Ignore", Read, [0, 1], "n", instance: true);
        Expect("Fetch", Read, [0], "saved");
        Expect("Save", Write, [0, 1], "saved");
        Expect("Length", Read, [0, 1], array: 0);
        Expect("At", Read, [0, 1, 2], array: 0, index: 0);
        Expect("Set", Write, [0, 1, 2, 3], array: 0, index: 0);
        Expect("Indexed", Read, [0, 1, 2], instance: true, array: 0, index: 0);
        // ldlen succeeds even though the subsequent store always fails.
        Expect("PastEnd", Read, [0, 1, 2], array: 0, other: Unknown);
        Expect("BeforeThrow", Write, [0, 1, 2], "n", instance: true);
        Expect("BeforeGap", Write, [0, 1, 2], "n", instance: true, other: Unknown);

        foreach (var name in new[] { "AfterGap", "AfterDivision", "ViaCall", "NullReceiver",
            "BadStore", "OutOfRange", "Second", "ReferenceArray", "Branch", "Generic", "GenericOwner", "Identity" })
        {
            var subject = Analyze(name);
            var original = (subject.NoRead, subject.NoWrite);
            var result = subject.CheckFirstAccess(new(150));
            if (result.Witness != null || !ReferenceEquals(result.Subject, subject) ||
                (result.NoRead, result.NoWrite) != original || (subject.NoRead, subject.NoWrite) != original ||
                name == "Identity" && (result.NoRead, result.NoWrite) != (Proved, Proved))
                throw new Exception($"Unexpected first access or changed guarantee in {name}");
        }

        var set = Analyze("Set");
        var limited = set.CheckFirstAccess(new(1));
        if (limited.Witness != null || limited.Reason == null ||
            (limited.NoRead, limited.NoWrite) != (Proved, Unknown) ||
            (set.NoRead, set.NoWrite) != (Proved, Unknown))
            throw new Exception("Exhaustion changed the unconditional answer for Set");
        var retry = set.CheckFirstAccess(new(150));
        if (retry.Witness == null || (retry.NoRead, retry.NoWrite) != (Proved, Refuted))
            throw new Exception("Exhaustion affected a later attempt on the same summary");
        int cost = checked((int)retry.Work);
        if (set.CheckFirstAccess(new(cost - 1)) is not { Witness: null, Reason: "Work limit", NoWrite: Unknown } ||
            set.CheckFirstAccess(new(cost)) is not { Witness: not null, Reason: null, NoWrite: Refuted })
            throw new Exception("Witness materialization must fit in the budget");
        try
        {
            set.CheckFirstAccess(cancellationToken: new CancellationToken(true));
            throw new Exception("Cancelled first access check returned");
        }
        catch (OperationCanceledException) { }

        // Keep the input identity on rejection. A direct IL trace cannot
        // establish the effects of a native implementation of the same method.
        var unsupported = (byte[])bytes.Clone();
        int flags = pe.PEHeaders.CorHeaderStartOffset + 16;
        unsupported[flags] &= unchecked((byte)~(int)CorFlags.ILOnly);
        string digest = Convert.ToHexStringLower(SHA256.HashData(unsupported));
        var rejected = session.Update(implementation: unsupported);
        unsupported[flags] = bytes[flags];
        var failure = rejected.AnalyzeStorageEffects(set.DefinitionToken);
        if (failure.Complete || failure.Reason != "Expected a managed IL image" || failure.Version != digest ||
            !failure.Dependencies.IsEmpty || rejected.RetainedStorageBodies != 0 ||
            failure.CheckFirstAccess() is not { Witness: null, NoRead: Unknown, NoWrite: Unknown } ||
            rejected.Update().AnalyzeStorageEffects(set.DefinitionToken).Version != "" ||
            rejected.Update(implementation: bytes).AnalyzeStorageEffects(set.DefinitionToken).Version != set.Version)
            throw new Exception("Rejected input was lost or reused across snapshots");
    }
}
