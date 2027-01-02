using System.Collections.Immutable;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using Immutive.SemanticsAnalysis;
using Microsoft.CodeAnalysis;
using static Immutive.SemanticsAnalysis.Verdict;

internal static class StorageTargetChecks
{
    private const string Code = """
        class Other<T, U> { public int Pick(int x) => 0; }
        class Plain { public int Pick(int x) => x; }
        class Box<T> : Plain
        {
            public int Pick(long wide) => 0;
            public new int Pick(int narrow) => narrow;
            public U Map<U, V>(U first, V second) => first;
            public int Order<U>(T left, U right) => 1;
            public int Order<U>(U first, T second) => 2;
            public virtual int Open() => 0;
            public int Size => 0;
            [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.InternalCall)]
            public static extern int Runtime();
        }
        class Child : Box<int> { int Direct() => base.Open(); }
        class Probe
        {
            static int Keep<T>(int x) => x;
            static int Pair<T, U>(int x) => x;
            static int Single() => Keep<int>(1);
            static int Again() => Keep<int>(2);
            static int Narrow(Box<int> b) => b.Pick(1);
            static int Wide(Box<int> b) => b.Pick(1L);
            static int Relay(Box<int> b) => Narrow(b);
            static int Mixed(Box<int> b) => b.Map<int, long>(1, 2L);
            static int Forward<T, U>(Box<T> b, T t, U u) => b.Order<U>(t, u);
            static int Reverse<T, U>(Box<T> b, T t, U u) => b.Order<U>(u, t);
            static string Show<T>(T t) => t.ToString();
            static int Dispatch(Box<int> b) => b.Open();
            static Box<int> Create() => new Box<int>();
            static int Property(Box<int> b) => b.Size;
            static int Opaque() => Box<int>.Runtime();
            static int External(int n) => System.Math.Abs(n);
            static int[] Foreign() => System.Array.Empty<int>();
        }
        """;

    internal static void Run()
    {
        Check(OptimizationLevel.Debug);
        Check(OptimizationLevel.Release);
        Console.WriteLine("Passed local declaration candidates, generic arities, coverage and lookup limits.");
    }

    private static void Check(OptimizationLevel level)
    {
        var bytes = StorageInputs.Emit(Code, level);
        using var pe = new PEReader(new MemoryStream(bytes));
        var md = pe.GetMetadataReader();
        var session = new AnalysisSession(implementation: bytes);
        TypeDefinitionHandle Type(string name) => md.TypeDefinitions.Single(h =>
            md.StringComparer.Equals(md.GetTypeDefinition(h).Name, name));
        // Parameter names label the overloads independently of signature matching.
        int Id(string name, string owner = "Probe", string? label = null) =>
            MetadataTokens.GetToken(md.GetTypeDefinition(Type(owner)).GetMethods().Single(h =>
            {
                var m = md.GetMethodDefinition(h);
                return md.StringComparer.Equals(m.Name, name) && (label == null ||
                    m.GetParameters().Any(p => md.StringComparer.Equals(md.GetParameter(p).Name, label)));
            }));
        StorageEffectSummary Subject(string name) => session.AnalyzeStorageEffects(Id(name));
        StorageGap Expect(StorageEffectSummary subject, int target, HandleKind kind = HandleKind.MemberReference)
        {
            var gap = subject.Gaps.Single();
            var result = subject.FindLocalTarget(gap);
            Require(gap.Kind == StorageGapKind.ExternalCall && MetadataTokens.EntityHandle(gap.Operand).Kind == kind &&
                ReferenceEquals(result.Subject, subject) && result.Gap == gap && result.Complete && result.Reason == null &&
                result.CandidateToken == target && result.Work > 0, subject.Method + " " + result.Reason);
            int cost = checked((int)result.Work);
            Miss(subject, gap, new(cost - 1));
            var retry = subject.FindLocalTarget(gap, new(cost));
            Require(retry.Complete && retry.Work == cost && retry.CandidateToken == target, "lookup budget");
            return gap;
        }

        const string box = "Box`1";
        var single = Subject("Single");
        var spec = Expect(single, Id("Keep"), HandleKind.MethodSpecification);
        var narrow = Subject("Narrow");
        var member = Expect(narrow, Id("Pick", box, "narrow"));
        var wide = Expect(Subject("Wide"), Id("Pick", box, "wide"));
        Expect(Subject("Mixed"), Id("Map", box), HandleKind.MethodSpecification);
        // !0 and !!0 remain distinct in the declaration even when T and U coincide.
        Expect(Subject("Forward"), Id("Order", box, "left"), HandleKind.MethodSpecification);
        Expect(Subject("Reverse"), Id("Order", box, "first"), HandleKind.MethodSpecification);
        Expect(Subject("Property"), Id("get_Size", box));
        Expect(Subject("Create"), Id(".ctor", box));
        var direct = Expect(session.AnalyzeStorageEffects(Id("Direct", "Child")), Id("Open", box));
        Require(direct.Operand == Subject("Dispatch").Gaps.Single().Operand, "same slot via call and callvirt");
        Require(Expect(Subject("Relay"), Id("Pick", box, "narrow")) == member, "gap in nested body");

        foreach (string name in new[] { "Dispatch", "Opaque", "External", "Foreign", "Show" })
        {
            var subject = Subject(name);
            Miss(subject, subject.Gaps.Single());
        }
        var cut = session.AnalyzeLocalStorageEffects(Id("Relay"));
        Miss(cut, cut.Gaps.Single());
        Miss(cut, member);
        Miss(single, Subject("Again").Gaps.Single());
        Miss(narrow, member with { Operand = wide.Operand });
        Miss(narrow, member with { Offset = member.Offset + 1 });
        Miss(narrow, member with { Version = "" });
        Miss(narrow, member with { Kind = StorageGapKind.UnexpandedCall });
        Miss(session.AnalyzeStorageEffects(Id("Single"), new(0)), spec);

        var target = session.AnalyzeStorageEffects(narrow.FindLocalTarget(member).CandidateToken!.Value);
        var stored = new StoredILSession(bytes).AnalyzeStorageEffects(Id("Narrow"));
        Expect(stored, target.DefinitionToken);
        Require(!stored.ComposeTargets(new Dictionary<StorageGap, ImmutableArray<StorageEffectSummary>>
            { [member] = [target] }).Complete, "mixed execution models");
        var joined = narrow.ComposeTargets(new Dictionary<StorageGap, ImmutableArray<StorageEffectSummary>>
            { [member] = [target] });
        Require(joined.Complete && joined.RemainingGaps.IsEmpty && joined.RequiredTargets.ContainsKey(member) &&
            (joined.NoReadWhenCovered, joined.NoWriteWhenCovered) == (Proved, Proved) &&
            (joined.NoRead, joined.NoWrite) == (Unknown, Unknown) && narrow.Gaps.Single() == member,
            "candidate alone cannot establish coverage");
        try
        {
            narrow.FindLocalTarget(member, cancellationToken: new CancellationToken(true));
            throw new InvalidDataException("Cancelled lookup returned");
        }
        catch (OperationCanceledException) { }

        int start = pe.PEHeaders.MetadataStartOffset;
        int Row(TableIndex table, int token) => start + md.GetTableMetadataOffset(table) +
            ((token & 0xffffff) - 1) * md.GetTableRowSize(table);
        int Blob(BlobHandle handle) => start + md.GetHeapMetadataOffset(HeapIndex.Blob) + MetadataTokens.GetHeapOffset(handle);
        StorageEffectSummary Edited(byte[] image, string name) =>
            new AnalysisSession(implementation: image).AnalyzeStorageEffects(Id(name));

        // A MemberRef can name a TypeDef directly. Box<int> also satisfies Plain's receiver type.
        var plain = bytes.ToArray();
        plain[Row(TableIndex.MemberRef, member.Operand)] = checked((byte)(MetadataTokens.GetRowNumber(Type("Plain")) << 3));
        Expect(Edited(plain, "Narrow"), Id("Pick", "Plain"));

        // Preserve the argument lists while changing each definition to one with higher arity.
        var wrongMethod = bytes.ToArray();
        wrongMethod[Row(TableIndex.MethodSpec, spec.Operand)] = checked((byte)((Id("Pair") & 0xffffff) << 1));
        var badMethod = Edited(wrongMethod, "Single");
        Miss(badMethod, badMethod.Gaps.Single());
        var parent = md.GetMemberReference((MemberReferenceHandle)MetadataTokens.EntityHandle(member.Operand)).Parent;
        var signature = md.GetTypeSpecification((TypeSpecificationHandle)parent).Signature;
        var wrongType = bytes.ToArray();
        // One-byte length, GENERICINST, CLASS, then the TypeDefOrRef coded index.
        wrongType[Blob(signature) + 3] = checked((byte)(MetadataTokens.GetRowNumber(Type("Other`2")) << 2));
        var badType = Edited(wrongType, "Narrow");
        Miss(badType, badType.Gaps.Single());

        // Equal signature bytes at distinct heap offsets still yield two candidates.
        BlobHandle Pick(string label) => md.GetMethodDefinition((MethodDefinitionHandle)
            MetadataTokens.EntityHandle(Id("Pick", box, label))).Signature;
        var ambiguous = bytes.ToArray();
        md.GetBlobBytes(Pick("narrow")).CopyTo(ambiguous, Blob(Pick("wide")) + 1);
        var duplicate = Edited(ambiguous, "Narrow");
        Miss(duplicate, duplicate.Gaps.Single());
    }

    private static void Miss(StorageEffectSummary subject, StorageGap gap, AnalysisOptions? options = null)
    {
        var result = subject.FindLocalTarget(gap, options);
        Require(ReferenceEquals(result.Subject, subject) && result.Gap == gap && !result.Complete &&
            result.Reason != null && result.CandidateToken == null, "unexpected candidate for " + gap);
    }

    private static void Require(bool ok, string reason)
    {
        if (!ok) throw new InvalidDataException(reason);
    }
}
