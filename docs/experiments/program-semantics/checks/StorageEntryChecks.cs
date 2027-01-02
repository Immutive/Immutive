using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using Immutive.SemanticsAnalysis;
using Microsoft.CodeAnalysis;
using static Immutive.SemanticsAnalysis.StorageAccess;
using static Immutive.SemanticsAnalysis.StorageEntryCondition;
using static Immutive.SemanticsAnalysis.Verdict;

internal static class StorageEntryChecks
{
    private const string Code = """
        abstract class Empty { int absent; int Read() => absent; }
        class Box<T> { T item; T Fetch() => item; void Set(T x) => item = x; }
        struct Cell
        {
            int value;
            int Load() => value;
            public Cell(int x) => value = x;
            void BeforeThrow(int x) { value = x; throw null; }
        }
        class Probe
        {
            int n;
            static int shared;
            volatile int flag;
            int Data => n;
            int Generic<T>(T arg) => n;
            static int Constant() => 0;
            static int BeforeCall() => shared + Constant();
            static int Copy(int x) => shared = x;
            int Late(int a, int b, int c, object[] items) => items.Length;
            int Second(int[] a, byte[] b) => b[0];
            static void Store(double[] a) { a[0] = 1.25; }
            static int PastEnd(int[] a) => a[a.Length];
            static int At(int[] a, int i) => a[i];
            static int One(int[] a) => a[1];
            static int NoArray() => ((int[])null).Length;
            static void Covariant(object[] a, object x) => a[0] = x;
            int Other(Probe p) => p.n;
            int Fenced() => flag;
            static int AfterCall() => Constant() + shared;
            static int Branch(bool b) => b ? shared : 0;
            static int Divide(int d) => 1 / d + shared;
        }
        """;

    internal static void Run()
    {
        foreach (var level in new[] { OptimizationLevel.Debug, OptimizationLevel.Release })
            Check(level);
    }

    private static void Check(OptimizationLevel level)
    {
        var bytes = StorageInputs.Emit(Code, level);
        using var pe = new PEReader(new MemoryStream(bytes));
        var md = pe.GetMetadataReader();
        var session = new AnalysisSession(implementation: bytes);
        var stored = new StoredILSession(bytes);
        int Id(string name) => MetadataTokens.GetToken(md.MethodDefinitions.Single(h =>
            md.StringComparer.Equals(md.GetMethodDefinition(h).Name, name) && (name != ".ctor" ||
            md.StringComparer.Equals(md.GetTypeDefinition(md.GetMethodDefinition(h).GetDeclaringType()).Name, "Cell"))));
        StorageEffectSummary Subject(string name) => session.AnalyzeStorageAbsence(Id(name));
        var entry = session.AnalyzeEntryAccess(Id("Fetch"));
        if (!entry.Complete || entry.Subject != null || session.RetainedStorageBodies != 0 ||
            session.AnalyzeEntryAccess(0x04000001).Complete || new AnalysisSession().AnalyzeEntryAccess(Id("Read")).Complete)
            throw new InvalidDataException("Unexpected whole-body retention or invalid entry");
        int Field(string name) => name == "item"
            ? MetadataTokens.GetToken(md.MemberReferences.Single(h => md.StringComparer.Equals(md.GetMemberReference(h).Name, name)))
            : MetadataTokens.GetToken(md.FieldDefinitions.Single(h => md.StringComparer.Equals(md.GetFieldDefinition(h).Name, name)));

        void Expect(string name, StorageAccess access, int offset, StorageEntryCondition condition,
            string? field = null, int? parameter = null)
        {
            var subject = Subject(name);
            var before = (subject.NoRead, subject.NoWrite);
            var check = subject.AnalyzeEntryAccess();
            var site = new StorageSite(subject.DefinitionToken, offset, access);
            int? operand = field == null ? null : Field(field);
            if (!subject.Complete || !subject.PossibleSites.Contains(site) || !ReferenceEquals(check.Subject, subject) ||
                check.Work <= 0 || check.Reason != null || check.UnderCondition != Proved || check.Required is not { } r ||
                r.Site != site || r.Condition != condition || r.Parameter != parameter || r.FieldOperand != operand ||
                (subject.NoRead, subject.NoWrite) != before)
                throw new InvalidDataException($"Entry condition in {level} {name} at {site} {check.Reason}");
            int cost = checked((int)check.Work);
            Miss(subject, new(cost - 1));
            var retry = subject.AnalyzeEntryAccess(new(cost));
            if (retry.Work != cost || retry.UnderCondition != Proved || retry.Required?.Site != site)
                throw new InvalidDataException("Entry budget in " + name);
            int id = subject.DefinitionToken;
            foreach (var direct in new[] { session.AnalyzeEntryAccess(id, new(cost)), stored.AnalyzeEntryAccess(id, new(cost)) })
            {
                ISemanticSummary fact = direct;
                if (direct.Subject != null || !fact.Complete || !fact.RequiresInitializedEnvironment ||
                    direct.Work != cost || direct.Version != subject.Version || direct.DefinitionToken != id ||
                    !fact.Dependencies.SequenceEqual([new Dependency(subject.Method, subject.Version, EvidenceKind.IL)]) ||
                    direct.Required is not { } d || d.Site != site || d.Condition != condition ||
                    d.Parameter != parameter || d.FieldOperand != operand ||
                    fact.ExecutionAssumptions.Contains("stored CIL") != (direct.CodeModel == StorageCodeModel.StoredIL))
                    throw new InvalidDataException("Changed direct entry proof for " + name);
            }
            var limited = session.AnalyzeEntryAccess(id, new(cost - 1));
            if (limited.UnderCondition != Unknown || limited.Reason != "Work limit" ||
                limited.Required != null || !limited.Dependencies.IsEmpty)
                throw new InvalidDataException("Incomplete proof for " + name);
        }

        int nop = level == OptimizationLevel.Debug ? 1 : 0;
        Expect("Read", Read, 1, ValidThis, "absent");
        Expect("Fetch", Read, 1, ValidThis, "item");
        Expect("Set", Write, 2, ValidThis, "item");
        Expect("Load", Read, 1, ValidThis, "value");
        Expect("get_Data", Read, 1, ValidThis, "n");
        Expect("Generic", Read, 1, ValidThis, "n");
        Expect("BeforeThrow", Write, nop + 2, ValidThis, "value");
        Expect("BeforeCall", Read, 0, ValidEntry, "shared");
        Expect("Copy", Write, 2, ValidEntry, "shared");
        Expect("Late", Read, 2, NonNullArray, parameter: 3);
        Expect("Second", Read, 2, NonEmptyVector, parameter: 1);
        Expect("Store", Write, nop + 11, NonEmptyVector, parameter: 0);
        Expect("PastEnd", Read, 2, NonNullArray, parameter: 0);

        foreach (string name in new[] { ".ctor", "At", "One", "NoArray", "Covariant", "Other", "Fenced",
            "AfterCall", "Branch", "Divide", "Constant" })
            Miss(Subject(name));
        Miss(session.AnalyzeStorageEffects(Id("Read"), new(0)), complete: false);
        // Empty has no concrete subtype here. Conversely a chosen zero index can succeed in At.
        if (Subject("Read").CheckFirstAccessAcrossCalls().Witness != null || Subject("At").CheckFirstAccess().NoRead != Refuted)
            throw new InvalidDataException("Conditional requirement confused with existence");
        try
        {
            Subject("Read").AnalyzeEntryAccess(cancellationToken: new CancellationToken(true));
            throw new InvalidDataException("Cancelled entry check returned");
        }
        catch (OperationCanceledException) { }
    }

    private static void Miss(StorageEffectSummary subject, AnalysisOptions? options = null, bool complete = true)
    {
        var check = subject.AnalyzeEntryAccess(options);
        if (subject.Complete != complete || !ReferenceEquals(check.Subject, subject) || check.UnderCondition != Unknown ||
            check.Reason == null || check.Required != null)
            throw new InvalidDataException("Unexpected entry requirement in " + subject.Method);
    }
}
