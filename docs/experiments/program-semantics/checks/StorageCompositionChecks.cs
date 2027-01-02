using System.Collections.Immutable;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using Immutive.SemanticsAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using static Immutive.SemanticsAnalysis.Verdict;

internal static class StorageCompositionChecks
{
    private const string Code = """
        abstract class Node
        {
            protected static int value;
            public abstract int Step(Node next, int n);
            public static int Start(Node a, Node b, int n) => a.Step(b, n);
            public static int Branch(Node a, Node b, int n)
            {
                if (n > 0) return a.Step(b, n);
                return b.Step(a, 2);
            }
            public static void Repeat(Node a, Node b, int n)
            {
                while (n > 0) { a.Step(b, n); a = b; n--; }
            }
            public static int Left(int n) => n == 0 ? value : Right(n - 1);
            public static int Right(int n) => Left(n);
        }
        sealed class Relay : Node
        {
            public override int Step(Node next, int n) => n <= 0 ? 0 : next.Step(this, n - 1);
        }
        sealed class Reader : Node { public override int Step(Node next, int n) => value; }
        sealed class Writer : Node
        {
            public override int Step(Node next, int n) { value = n; return checked(n + 1); }
        }
        """;

    internal static void Run()
    {
        foreach (var level in new[] { OptimizationLevel.Debug, OptimizationLevel.Release })
            Check(level);
    }

    private static void Check(OptimizationLevel level)
    {
        byte[] Emit(string code)
        {
            var compilation = CSharpCompilation.Create("Composition", [CSharpSyntaxTree.ParseText(code)],
                [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: level,
                    deterministic: true));
            using var stream = new MemoryStream();
            var result = compilation.Emit(stream);
            Require(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
            return stream.ToArray();
        }
        byte[] bytes = Emit(Code);
        using var pe = new PEReader(new MemoryStream(bytes));
        var md = pe.GetMetadataReader();
        var session = new AnalysisSession(implementation: bytes);
        StorageEffectSummary Local(string method, string type = "Node")
        {
            var owner = md.TypeDefinitions.Select(md.GetTypeDefinition).Single(t => md.StringComparer.Equals(t.Name, type));
            var handle = owner.GetMethods().Single(h => md.StringComparer.Equals(md.GetMethodDefinition(h).Name, method));
            return session.AnalyzeLocalStorageEffects(MetadataTokens.GetToken(handle));
        }

        var start = Local("Start");
        var relay = Local("Step", "Relay");
        var read = Local("Step", "Reader");
        var write = Local("Step", "Writer");
        var outer = start.Gaps.Single();
        var inner = relay.Gaps.Single();
        var self = new Dictionary<StorageGap, ImmutableArray<StorageEffectSummary>> { [inner] = [relay] };
        var stored = new StoredILSession(bytes);
        var savedRelay = stored.AnalyzeLocalStorageEffects(relay.DefinitionToken);
        var storedSelf = new Dictionary<StorageGap, ImmutableArray<StorageEffectSummary>> { [inner] = [savedRelay] };
        Require(savedRelay.Version == relay.Version && savedRelay.Gaps.SequenceEqual(relay.Gaps) &&
            savedRelay.CodeModel == StorageCodeModel.StoredIL && relay.CodeModel == StorageCodeModel.ImplementationIL &&
            savedRelay.ExecutionAssumptions != relay.ExecutionAssumptions, "Code model must survive identical bytes");
        Expect(savedRelay.ComposeTargets(storedSelf), Unknown, Unknown, Proved, Proved, Proved, Proved);
        foreach (var mixed in new[] { savedRelay.AssumingTargets(self), savedRelay.ComposeTargets(self),
                     relay.AssumingTargets(storedSelf), relay.ComposeTargets(storedSelf) })
            Require(!mixed.Complete && mixed.NoRead == Unknown && mixed.NoWrite == Unknown &&
                mixed.NoReadWhenCovered == Unknown && mixed.NoWriteWhenCovered == Unknown,
                "Cross-model substitution must not yield a guarantee");
        var once = relay.AssumingTargets(self);
        var recursive = relay.ComposeTargets(self);
        Expect(once, Unknown, Unknown, Unknown, Unknown, Proved, Proved);
        Expect(recursive, Unknown, Unknown, Proved, Proved, Proved, Proved);
        Require(once.RequiredTargets.ContainsKey(inner) && once.RemainingGaps.SequenceEqual([inner]) &&
            recursive.RemainingGaps.IsEmpty, "one level is distinct from recursive coverage");
        var map = new Dictionary<StorageGap, ImmutableArray<StorageEffectSummary>> { [inner] = [write] };
        var empty = start.ComposeTargets(map);
        Expect(empty, Unknown, Unknown, Unknown, Unknown, Proved, Proved);
        Require(empty.RequiredTargets.IsEmpty && empty.RemainingGaps.SequenceEqual([outer]), "unreachable mapping");
        Expect(write.ComposeTargets(map), Proved, Unknown, Proved, Unknown, Proved, Unknown);
        Expect(read.ComposeTargets(map), Unknown, Proved, Unknown, Proved, Unknown, Proved);

        map.Clear();
        map[outer] = [relay, read];
        var partial = start.ComposeTargets(map);
        Expect(partial, Unknown, Unknown, Unknown, Unknown, Unknown, Proved);
        Require(partial.RequiredTargets.Count == 1 && partial.RemainingGaps.SequenceEqual([inner]), "inner gap");
        Require(start.AssumingTargets(map).NoWriteWhenCovered == Unknown, "one level cannot close the cycle");
        map[inner] = [relay, read];
        var cycle = start.ComposeTargets(map);
        Expect(cycle, Unknown, Unknown, Unknown, Proved, Unknown, Proved);
        Require(cycle.RequiredTargets.Count == 2 && cycle.RemainingGaps.IsEmpty, "recursive coverage");
        map[inner] = [relay, read, write];
        Expect(start.ComposeTargets(map), Unknown, Unknown, Unknown, Unknown, Unknown, Unknown);
        Require(cycle.RequiredTargets[inner].Length == 2 && partial.RemainingGaps.Single() == inner &&
            start.NoWrite == Unknown, "later alternatives changed a previous answer");

        // Same slot, distinct offsets. A writer can store before checked addition throws.
        var branch = Local("Branch");
        var sites = branch.Gaps.OrderBy(g => g.Offset).ToArray();
        Require(sites.Length == 2 && sites[0].Operand == sites[1].Operand, "expected two uses of Step");
        map.Clear();
        map[sites[0]] = [write];
        var one = branch.ComposeTargets(map);
        Expect(one, Unknown, Unknown, Unknown, Unknown, Proved, Unknown);
        Require(one.RemainingGaps.SequenceEqual([sites[1]]), "second site discharged by the first");
        map[sites[1]] = [write];
        Expect(branch.ComposeTargets(map), Unknown, Unknown, Proved, Unknown, Proved, Unknown);

        // Repeat(reader, writer, 2) visits one instruction with two different receivers.
        var repeat = Local("Repeat");
        map.Clear();
        map[repeat.Gaps.Single()] = [read, write];
        Expect(repeat.ComposeTargets(map), Unknown, Unknown, Unknown, Unknown, Unknown, Unknown);
        map[repeat.Gaps.Single()] = [read];
        Expect(repeat.ComposeTargets(map), Unknown, Unknown, Unknown, Proved, Unknown, Proved);

        // Local cuts preserve their exact target even around a back edge.
        var left = Local("Left");
        var right = Local("Right");
        var back = right.Gaps.Single();
        map.Clear();
        map[left.Gaps.Single()] = [right];
        var open = left.ComposeTargets(map);
        Expect(open, Unknown, Unknown, Unknown, Unknown, Unknown, Proved);
        Require(open.RemainingGaps.SequenceEqual([back]), "missed recursive gap");
        map[back] = [left];
        var closed = left.ComposeTargets(map);
        Expect(closed, Unknown, Proved, Unknown, Proved, Unknown, Proved);
        Expect(right.ComposeTargets(map), Unknown, Proved, Unknown, Proved, Unknown, Proved);
        int cost = checked((int)closed.Work);
        Reject(left.ComposeTargets(map, new(WorkLimit: cost - 1)));
        Require(left.ComposeTargets(map, new(WorkLimit: cost)).NoWrite == Proved, "exact composition budget");
        map[back] = [right];
        Reject(left.ComposeTargets(map));
        map[back] = [];
        Reject(left.ComposeTargets(map));
        var changed = session.Update(implementation: Emit(Code.Replace("? value :", "? 1 :")));
        map[back] = [changed.AnalyzeLocalStorageEffects(left.DefinitionToken)];
        Reject(left.ComposeTargets(map));
        map[back] = [session.Update(implementation: bytes.ToArray()).AnalyzeLocalStorageEffects(left.DefinitionToken)];
        Expect(left.ComposeTargets(map), Unknown, Proved, Unknown, Proved, Unknown, Proved);
        map[back] = [new AnalysisSession(implementation: bytes.ToArray()).AnalyzeLocalStorageEffects(left.DefinitionToken)];
        Expect(left.ComposeTargets(map), Unknown, Proved, Unknown, Proved, Unknown, Proved);
        var cut = left.ComposeTargets(map, new(1));
        try { _ = cut.RemainingGaps; throw new Exception("empty gaps after cutoff"); }
        catch (InvalidOperationException) { }
        try { _ = cut.RequiredTargets; throw new Exception("empty conditions after cutoff"); }
        catch (InvalidOperationException) { }
        try { left.ComposeTargets(map, cancellationToken: new(true)); throw new Exception("cancel ignored"); }
        catch (OperationCanceledException) { }
    }

    private static void Expect(StorageCase s, Verdict read, Verdict write, Verdict coveredRead,
        Verdict coveredWrite, Verdict assumingRead, Verdict assumingWrite) =>
        Require(s.Complete && s.Work > 0 && s.NoRead == read && s.NoWrite == write &&
            s.NoReadWhenCovered == coveredRead && s.NoWriteWhenCovered == coveredWrite &&
            s.NoReadAssumingNoRemainingReads == assumingRead && s.NoWriteAssumingNoRemainingWrites == assumingWrite,
            s.Reason ?? $"wrong composition for {s.Subject.Method}");

    private static void Reject(StorageCase s) =>
        Require(!s.Complete && s.Reason != null && s.NoRead == Unknown && s.NoWrite == Unknown &&
            s.NoReadWhenCovered == Unknown && s.NoWriteWhenCovered == Unknown &&
            s.NoReadAssumingNoRemainingReads == Unknown && s.NoWriteAssumingNoRemainingWrites == Unknown,
            "invalid composition published a guarantee");

    private static void Require(bool ok, string reason)
    {
        if (!ok) throw new InvalidDataException(reason);
    }
}
