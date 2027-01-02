using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using Immutive.SemanticsAnalysis;
using Microsoft.CodeAnalysis;
using static Immutive.SemanticsAnalysis.StorageAccess;
using static Immutive.SemanticsAnalysis.StorageInput;
using static Immutive.SemanticsAnalysis.Verdict;

internal static class StorageTraceChecks
{
    private const string Code = """
        class Probe
        {
            int n;
            static int shared;
            int Get() => n;
            static int Via(Probe p) => p.Get();
            int FromThis() => Via(this);
            int FromNull(Probe p) => Via(p);
            int Constant() => 0;
            static int NullCall(Probe p) => p.Constant() + shared;
            void Set(int x) { n = x; throw null; }
            void BeforeThrow(int x) => Set(x);
            static void Skip() { }
            void Resume() { Skip(); Skip(); n = 0; }
            static int Fetch() => shared;
            static int Both() => shared = Fetch() + shared;
            static int Id(int x) => x;
            static int Element(int[] a, int i) => a[Id(i)];
            static int BadIndex(int[] a) => a[Id(1)];
            static void Put(int index, int[] a, int value) => a[index] = value;
            static void Forward(int[] a, object unused) => Put(0, a, 7);
            static void Second(int[] a, int[] b) => Put(0, b, 7);
            static int[] Echo(int[] a) => a;
            static int Size(int[] a) => Echo(a).Length;
            static int NullResult(int[] a, int[] b) => Echo(b)[0];
            static int Empty(int[] a, int[] b) => Echo(b).Length;
            static int Block() { return 0; }
            static int After() => Block() + shared;
            static int Fail() => throw null;
            static int AfterThrow() => Fail() + shared;
            public virtual int Open() => n;
            int Dispatch() => Open();
            static int Generic<T>() => shared;
            static int Specialize() => Generic<int>();
            static int External(int x) => System.Math.Abs(x) + shared;
            static int OtherType() => Other.Value() + shared;
            static int Construct() => new Probe().Get();
            static int Branch(bool b) => b ? 1 : Fetch();
            static int Compute(int x) => Id(x + 1) + shared;
            static int Loop() => Loop() + shared;
            static int Left() => Right() + shared;
            static int Right() => Left();
        }
        class Other { public static int Value() => 0; }
        """;

    internal static void Run()
    {
        var bytes = StorageInputs.Emit(Code, OptimizationLevel.Release);
        using var pe = new PEReader(new MemoryStream(bytes));
        var md = pe.GetMetadataReader();
        static int Token(MetadataReader image, string name) => MetadataTokens.GetToken(image.MethodDefinitions.Single(h =>
            image.StringComparer.Equals(image.GetMethodDefinition(h).Name, name)));
        int Id(string name) => Token(md, name);
        var probe = md.TypeDefinitions.Single(h => md.StringComparer.Equals(md.GetTypeDefinition(h).Name, "Probe"));
        var self = new StorageReceiver(StorageReceiverKind.ExactObject, MetadataTokens.GetToken(probe));
        var session = new AnalysisSession(implementation: bytes);
        var stored = new StoredILSession(bytes);

        // Each segment includes the call or ret that transfers control to the next one.
        void Expect(StorageAccess access, (string Method, int[] Offsets)[] segments, StorageInput[] inputs,
            string? field = null, bool instance = false, int? index = null)
        {
            string name = segments[0].Method;
            int id = Id(name);
            var path = segments.SelectMany(s => s.Offsets.Select(o => new StorageInstruction(Id(s.Method), o))).ToArray();
            var site = new StorageSite(path[^1].MethodToken, path[^1].Offset, access);
            int? token = field == null ? null : MetadataTokens.GetToken(md.FieldDefinitions.Single(h =>
                md.StringComparer.Equals(md.GetFieldDefinition(h).Name, field)));
            foreach (var summary in new[] { session.AnalyzeLocalStorageEffects(id), session.AnalyzeStorageAbsence(id),
                session.AnalyzeStorageEffects(id), stored.AnalyzeStorageEffects(id) })
            {
                var initial = (summary.NoRead, summary.NoWrite);
                var result = summary.CheckFirstAccessAcrossCalls();
                if (!summary.Complete || !ReferenceEquals(result.Subject, summary) || result.Reason != null || result.StoppedAt != null ||
                    result.Work <= 0 || result.NoRead != (access == Read ? Refuted : initial.NoRead) ||
                    result.NoWrite != (access == Write ? Refuted : initial.NoWrite) ||
                    result.Witness is not { } w || w.Site != site || !w.Path.SequenceEqual(path) ||
                    w.CodeModel != summary.CodeModel || w.Version != summary.Version ||
                    w.Receiver != (instance ? self : (StorageReceiver?)null) || !w.Arguments.SequenceEqual(inputs) ||
                    w.FieldToken != token || w.ArrayParameter != (field == null ? 0 : (int?)null) || w.ElementIndex != index ||
                    (summary.NoRead, summary.NoWrite) != initial || summary.CheckFirstAccess().Witness != null)
                    throw new InvalidDataException($"Unexpected trace for {name} at {result.Witness?.Site} {result.Reason}");
                int cost = checked((int)result.Work);
                Miss(summary, cost - 1);
                var retry = summary.CheckFirstAccessAcrossCalls(new(cost));
                if (retry.Work != cost || retry.Witness is not { } again || !again.Path.SequenceEqual(path))
                    throw new InvalidDataException("Trace budget boundary in " + name);
            }
        }

        Expect(Read, [("FromThis", [0, 1]), ("Via", [0, 1]), ("Get", [0, 1])], [], "n", instance: true);
        Expect(Write, [("BeforeThrow", [0, 1, 2]), ("Set", [0, 1, 2])], [Zero], "n", instance: true);
        Expect(Write, [("Resume", [0]), ("Skip", [0]), ("Resume", [5]), ("Skip", [0]),
            ("Resume", [10, 11, 12])], [], "n", instance: true);
        Expect(Read, [("Both", [0]), ("Fetch", [0])], [], "shared");
        Expect(Read, [("Element", [0, 1, 2]), ("Id", [0, 1]), ("Element", [7])], [SingleElementArray, Zero], index: 0);
        Expect(Write, [("Forward", [0, 1, 2, 3]), ("Put", [0, 1, 2, 3])], [SingleElementArray, Null], index: 0);
        Expect(Read, [("Size", [0, 1]), ("Echo", [0, 1]), ("Size", [6])], [SingleElementArray]);
        Expect(Read, [("After", [0]), ("Block", [0, 1]), ("After", [5])], [], "shared");

        foreach (string name in new[] { "Via", "FromNull", "NullCall", "BadIndex", "Second", "Empty", "AfterThrow",
            "Dispatch", "Specialize", "External", "OtherType", "Construct", "Branch", "Compute", "Loop", "Left", "Id", "NullResult" })
            Miss(session.AnalyzeStorageEffects(Id(name)), 500);
        Miss(session.AnalyzeStorageEffects(Id("Both"), new(0)), 500, complete: false);
        var failed = session.AnalyzeLocalStorageEffects(Id("FromNull")).CheckFirstAccessAcrossCalls();
        if (failed.StoppedAt != new StorageInstruction(Id("Via"), 1))
            throw new InvalidDataException("Lost nested stop location");
        var timed = session.AnalyzeLocalStorageEffects(Id("FromThis")).CheckFirstAccessAcrossCalls(new(500, TimeSpan.Zero));
        if (timed.Reason != "Time limit" || timed.StoppedAt != null || timed.NoRead != Unknown || timed.Witness != null)
            throw new InvalidDataException("Trace timeout");

        // Debug Block stores the return value in a local before the branch to ret.
        var debug = StorageInputs.Emit(Code, OptimizationLevel.Debug);
        using var symbols = new PEReader(new MemoryStream(debug));
        int after = Token(symbols.GetMetadataReader(), "After");
        Miss(new AnalysisSession(implementation: debug).AnalyzeStorageEffects(after), 500);
        var both = session.AnalyzeStorageEffects(Id("Both"));
        try
        {
            both.CheckFirstAccessAcrossCalls(cancellationToken: new CancellationToken(true));
            throw new InvalidDataException("Cancelled trace returned");
        }
        catch (OperationCanceledException) { }
        if (both.CheckFirstAccessAcrossCalls().NoRead != Refuted || both.CheckFirstAccess().Witness != null)
            throw new InvalidDataException("Cancelled trace changed a later query");
        var get = session.AnalyzeStorageEffects(Id("Get"));
        if (get.CheckFirstAccess().Witness is not { } original ||
            get.CheckFirstAccessAcrossCalls().Witness is not { } direct || original.Site != direct.Site ||
            !direct.Path.SequenceEqual(original.InstructionOffsets.Select(o => new StorageInstruction(Id("Get"), o))))
            throw new InvalidDataException("Direct trace disagreement");
    }

    private static void Miss(StorageEffectSummary summary, int limit, bool complete = true)
    {
        var expected = (summary.NoRead, summary.NoWrite);
        var result = summary.CheckFirstAccessAcrossCalls(new(limit));
        if (summary.Complete != complete || !ReferenceEquals(result.Subject, summary) ||
            result.Witness != null || result.Reason == null ||
            (result.NoRead, result.NoWrite) != expected || (summary.NoRead, summary.NoWrite) != expected)
            throw new InvalidDataException($"Unexpected trace or changed verdict for {summary.Method} at {limit}");
    }
}
