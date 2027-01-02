using System.Collections.Immutable;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using Immutive.SemanticsAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using static Immutive.SemanticsAnalysis.Verdict;

internal static class StorageCaseChecks
{
    private const string Code = """
        public interface I { int M(); }
        public abstract class Base { public abstract int M(); }
        sealed class Zero : Base { public override int M() => 0; }
        sealed class Reader : Base { int x; public override int M() => x; }
        sealed class Writer : Base { int x; public override int M() { x = 2; return 2; } }
        static class C
        {
            static int x;
            static C() { x = 4; }
            public static int Select(Base b) => b.M();
            public static int Dual(Base a, Base b) { a.M(); x = 5; return b.M(); }
            public static int Through(Base b) => Select(b);
            public static int Constant() => 2;
            public static int Direct() => Constant();
            public static int Mixed(Base b) { Constant(); x = 1; return b.M(); }
            public static int Constrained<T>(ref T receiver) where T : I => receiver.M();
            public static int Loop(int n) => n == 0 ? x : Other(n - 1);
            public static int Other(int n) => Loop(n);
        }
        """;

    internal static void Run()
    {
        var compilation = CSharpCompilation.Create("Choices", [CSharpSyntaxTree.ParseText(Code)],
            [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Release,
                deterministic: true));
        using var stream = new MemoryStream();
        Require(compilation.Emit(stream).Success, "compile storage choices");
        byte[] bytes = stream.ToArray();
        using var pe = new PEReader(new MemoryStream(bytes, writable: false));
        var md = pe.GetMetadataReader();
        int Id(string type, string name)
        {
            var owner = md.TypeDefinitions.Select(md.GetTypeDefinition).Single(t => md.StringComparer.Equals(t.Name, type));
            return MetadataTokens.GetToken(owner.GetMethods().Single(h => md.StringComparer.Equals(md.GetMethodDefinition(h).Name, name)));
        }
        var session = new AnalysisSession(implementation: bytes);
        Require(session.RetainedStorageBodies == 0, "eager storage analysis");
        StorageEffectSummary Read(string name) => session.AnalyzeStorageEffects(Id("C", name));
        var root = Read("Select");
        var zero = session.AnalyzeStorageEffects(Id("Zero", "M"));
        var reader = session.AnalyzeStorageEffects(Id("Reader", "M"));
        var writer = session.AnalyzeStorageEffects(Id("Writer", "M"));
        var gap = root.Gaps.Single();
        Require(gap.Kind == StorageGapKind.VirtualCall && gap.Operand == Id("Base", "M") &&
            root is { Complete: true, NoRead: Unknown, NoWrite: Unknown, NoReadBeforeGap: Proved,
                NoWriteBeforeGap: Proved, NoWriteAssumingNoGapWrites: Proved } &&
            ((ISemanticSummary)root).RequiresInitializedEnvironment, "open target or initialization assumption lost");

        var conditions = new Dictionary<StorageGap, ImmutableArray<StorageEffectSummary>>();
        Require(!root.AssumingTargets(conditions).Complete, "missing site");
        conditions[gap] = [];
        Require(!root.AssumingTargets(conditions).Complete, "empty coverage");
        conditions[gap] = [zero, reader];
        var selected = root.AssumingTargets(conditions);
        Require(selected is { Complete: true, NoReadWhenCovered: Unknown, NoWriteWhenCovered: Proved },
            "choice of reader and constant");
        conditions[gap] = [writer, zero];
        Require(root.AssumingTargets(conditions) is { NoReadWhenCovered: Proved, NoWriteWhenCovered: Unknown } &&
            selected.RequiredTargets[gap].SequenceEqual([zero, reader]) && root.NoWrite == Unknown, "alternative leaked");
        conditions[gap] = [zero, reader, writer];
        Require(root.AssumingTargets(conditions) is { NoReadWhenCovered: Unknown, NoWriteWhenCovered: Unknown },
            "some alternative is not all alternatives");
        conditions[gap] = [zero, root];
        Require(root.AssumingTargets(conditions).NoWriteWhenCovered == Unknown, "discarded nested gap");
        var changed = compilation.WithAssemblyName("OtherChoices");
        using var replacement = new MemoryStream();
        Require(changed.Emit(replacement).Success, "recompile storage choices");
        conditions[gap] = [session.Update(implementation: replacement.ToArray()).AnalyzeStorageEffects(zero.DefinitionToken)];
        Require(!root.AssumingTargets(conditions).Complete, "cross-version coverage");
        conditions[gap] = [zero];
        Require(root.AssumingTargets(conditions, new(1)) is
            { Complete: false, NoReadWhenCovered: Unknown, NoWriteWhenCovered: Unknown }, "budget on join");

        var dual = Read("Dual");
        var both = dual.Gaps.ToDictionary(g => g, _ => ImmutableArray.Create(zero));
        Require(dual.Gaps.Length == 2 && dual.NoWriteBeforeGap == Proved &&
            dual.AssumingTargets(both) is { NoReadWhenCovered: Proved, NoWriteWhenCovered: Unknown },
            "store after first gap cannot be erased by substitution");
        var through = Read("Through");
        Require(through.Gaps.Single() == gap && through.AssumingTargets(conditions).NoWriteWhenCovered == Proved,
            "transitive site identity");
        Require(Read("Constrained") is { NoReadBeforeGap: Unknown, Gaps: [{ Kind: StorageGapKind.ConstrainedCall }] },
            "receiver dereference before constrained dispatch");
        Require(Read("Loop") is { NoWrite: Proved, NoRead: Unknown } &&
            Read("Other") is { NoWrite: Proved, NoRead: Unknown }, "cycle from both roots");

        var direct = Read("Direct");
        var mixed = Read("Mixed");
        var mixedLocal = session.AnalyzeLocalStorageEffects(mixed.DefinitionToken);
        Require(mixed is { NoWriteBeforeGap: Unknown, Gaps.Length: 1 } &&
            mixedLocal is { NoWriteBeforeGap: Proved, NoWriteInBody: Unknown, Gaps.Length: 2 } &&
            mixedLocal.Gaps.MinBy(g => g.Offset).Kind == StorageGapKind.UnexpandedCall &&
            Read("Mixed").NoWriteBeforeGap == Unknown, "earliest transfer depends on the query");
        int id = direct.DefinitionToken;
        var local = session.AnalyzeLocalStorageEffects(id);
        var atCall = local.Gaps.Single();
        Require(direct is { NoRead: Proved, NoWrite: Proved } &&
            local is { NoRead: Unknown, NoWrite: Unknown, NoWriteBeforeGap: Proved, NoWriteInBody: Proved } &&
            atCall.Kind == StorageGapKind.UnexpandedCall, "local scope or closure");
        var same = session.Update(implementation: bytes.ToArray());
        Require(same.RetainedStorageBodies == session.RetainedStorageBodies &&
            same.AnalyzeStorageEffects(id) is { ReusedBodies: 2, ScannedBodies: 0 } &&
            session.Update(implementation: replacement.ToArray()).RetainedStorageBodies == 0, "snapshot cache scope");
        conditions.Clear();
        conditions[atCall] = [zero];
        Require(!local.AssumingTargets(conditions).Complete, "substituted wrong direct target");
        conditions[atCall] = [Read("Constant")];
        Require(local.AssumingTargets(conditions).NoWriteWhenCovered == Proved, "correct direct target");
        var cut = session.AnalyzeStorageEffects(id, new(checked((int)direct.Work - 1)));
        Require(!cut.Complete && cut.NoWriteAssumingNoGapWrites == Unknown && cut.NoWrite == Unknown &&
            session.AnalyzeStorageEffects(id, new((int)direct.Work)).NoWrite == Proved &&
            session.AnalyzeLocalStorageEffects(id, new((int)local.Work)).Complete, "cutoff");
        try { _ = cut.Gaps; throw new Exception("empty gaps on exhausted budget"); }
        catch (InvalidOperationException) { }
        try { _ = cut.PossibleSites; throw new Exception("empty sites on exhausted budget"); }
        catch (InvalidOperationException) { }
        Require(!session.AnalyzeStorageEffects(0x04000001).Complete &&
            !session.AnalyzeStorageEffects(0x06000000).Complete &&
            !session.AnalyzeStorageEffects(0x06ffffff).Complete &&
            !session.AnalyzeStorageEffects(Id("Base", "M")).Complete &&
            !new AnalysisSession(compilation, bytes).AnalyzeStorageEffects(id).Complete, "wrong entry domain");
        try { session.AnalyzeStorageEffects(id, cancellationToken: new(true)); throw new Exception("cancel ignored"); }
        catch (OperationCanceledException) { }
        Console.WriteLine("Passed open call alternatives, conditional coverage, local cuts, cycles, versions and budgets.");
    }

    private static void Require(bool ok, string reason)
    {
        if (!ok) throw new InvalidDataException(reason);
    }
}
