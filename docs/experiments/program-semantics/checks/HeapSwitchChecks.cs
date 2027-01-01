using System.Buffers.Binary;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using Immutive.SemanticsAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using static Immutive.SemanticsAnalysis.HeapLocation;
using static Immutive.SemanticsAnalysis.HeapValue;

internal static class HeapSwitchChecks
{
    private const string Code = """
        class Cell { public int Value; }
        sealed class Leaf : Cell { }
        class Root
        {
            public virtual Cell Pick(int n) => null;
            public virtual Cell Relay(int n) => null;
        }
        class Open : Root { public override Cell Pick(int n) => null; }
        sealed class D : Root
        {
            public Cell A, B;
            public int Mark, Tag;
            public override Cell Pick(int n)
            {
                Mark = 7;
                switch (n)
                {
                    case 0: return A;
                    case 1: case 5: return B;
                    case 2: Mark = 21; return null;
                    case 4: Mark = checked(A.Value + 1); return B;
                    case 6: return null;
                    case 7: return A;
                    default: Mark = 99; return A;
                }
            }
            public override Cell Relay(int n) => Pick(n);
            public Cell Ordinary() => A;
        }
        static class Ops
        {
            public static Cell Publish(D d, int n)
            {
                switch (n)
                {
                    case 0: return d.A;
                    case 1: return d.B;
                    case 2: return new Cell();
                    case 3: return d.A;
                    case 4: return d.B;
                    default: return null;
                }
            }
            public static int Via(D d) => Select(d, d.Tag);
            public static int Select(D d, int n)
            {
                switch (n)
                {
                    case 0: return 8;
                    case 1: return d.Mark;
                    case 2: return 13;
                    case 3: d.Mark = 17; return 19;
                    case 4: return 23;
                    default: return 29;
                }
            }
        }
        """;

    private const string Pick = "D.Pick(this D,int)";
    private static readonly HeapState Input = new HeapState().Object(1, "D").Object(2, "Cell").Object(3, "Leaf")
        .Object(4, "Cell").Field(1, "A", Ref(2)).Field(1, "B", Ref(4)).Field(1, "Mark", Int(-1))
        .Field(1, "Tag", Int(3)).Field(2, "Value", Int(42));

    internal static void Run()
    {
        foreach (var level in new[] { OptimizationLevel.Debug, OptimizationLevel.Release })
        {
            var image = Emit(Code, level);
            CheckTable(image);
            var session = new AnalysisSession(implementation: image);
            Require(!session.AnalyzeHeap(Pick).Complete, "ordinary mode accepted virtual entry");
            var pick = session.AnalyzeHeapOverride(Pick);
            Require(pick is { Complete: true, IsInstance: true, Method: Pick, ResultType: "Cell" } &&
                pick.AnalyzeEffects() is { Complete: true, NoEscape: Verdict.Proved }, pick.Reason ?? Pick);
            Points(pick);
            Ordinary(session);
            var leaf = Input.Field(1, "B", Ref(3));
            var known = session.AnalyzeHeapOverride(Pick, runtimeTypes: ["Leaf"]);
            Require(known.Evaluate(leaf, Ref(1), Int(1)).ReturnValue == Ref(3) &&
                pick.Evaluate(leaf, Ref(1), Int(1)).Outcome == HeapOutcome.Unknown &&
                !session.AnalyzeHeap(Pick).Complete && !session.AnalyzeHeapOn(Pick, "D").Complete,
                "mode or runtime evidence leaked");
            foreach (string key in new[] { "Open.Pick(this Open,int)", "Root.Pick(this Root,int)",
                "D.Ordinary(this D)", "D.Relay(this D,int)" })
                Require(!session.AnalyzeHeapOverride(key).Complete, "unsupported override " + key);
            Require(!new AnalysisSession(implementation: image, options: new(1)).AnalyzeHeapOverride(Pick).Complete &&
                pick.Evaluate(Input, [Ref(1), Int(0)], new(1)).Outcome == HeapOutcome.Unknown, "work limit");

            var cold = Emit(Code.Replace("public Cell A, B;", "static D() { } public Cell A, B;"), level);
            var next = session.Update(implementation: cold);
            var conditional = next.AnalyzeHeapOverrideAssumingInitializedTypes(Pick, runtimeTypes: ["Leaf"]);
            Require(conditional.RequiredInitialization?.TypeName == "D" &&
                conditional.Evaluate(leaf, Ref(1), Int(5)).ReturnValue == Ref(3) &&
                !next.AnalyzeHeapOverride(Pick).Complete && !next.AnalyzeHeapAssumingInitializedTypes(Pick).Complete,
                conditional.Reason ?? "initializer or entry mode");
            // Move only table entry 5. The bodies at both targets remain unchanged.
            var changed = Emit(Code.Replace("case 0: return A;", "case 0: case 5: return A;")
                .Replace("case 1: case 5: return B;", "case 1: return B;"), level);
            foreach (var edit in new[] { session.Update(implementation: changed), new AnalysisSession(implementation: changed) })
                Require(edit.AnalyzeHeapOverride(Pick).Evaluate(Input, Ref(1), Int(5)).ReturnValue == Ref(2) &&
                    edit.AnalyzeHeapOverride(Pick).Evaluate(Input, Ref(1), Int(1)).ReturnValue == Ref(4) &&
                    pick.Evaluate(Input, Ref(1), Int(5)).ReturnValue == Ref(4), "stale switch target");
        }
        Console.WriteLine("Passed override selection, switch tables, branch effects, fault prefixes and mode isolation.");
    }

    private static void Points(HeapSummary pick)
    {
        var mark = Field(1, "Mark");
        foreach (var (n, after, slot) in new[] { (int.MinValue, 99, "A"), (-1, 99, "A"), (0, 7, "A"),
            (1, 7, "B"), (2, 21, ""), (3, 99, "A"), (4, 43, "B"), (5, 7, "B"), (6, 7, ""), (7, 7, "A"),
            (8, 99, "A"), (int.MaxValue, 99, "A") })
        {
            var expected = new List<(HeapLocation, bool)> { (mark, true) };
            if (n == 4) expected.AddRange([(Field(1, "A"), false), (Field(2, "Value"), false)]);
            if (after != 7) expected.Add((mark, true));
            if (slot != "") expected.Add((Field(1, slot), false));
            var r = pick.Evaluate(Input, Ref(1), Int(n));
            Require(r.ReturnValue == (slot == "" ? Null : Input.Field(1, slot)) &&
                r.ReturnDependencies.SequenceEqual(slot == "" ? [] : new[] { Field(1, slot) }) &&
                r.After.Int32Field(1, "Mark") == after && r.ControlDependencies.Contains(Argument(1)) &&
                r.Effects.Select(a => (a.Location, a.Write)).SequenceEqual(expected), r.Reason ?? "case " + n);
        }
        Require(pick.Evaluate(Input, Null, Int(4)) is { Exception: nameof(NullReferenceException), Effects.IsEmpty: true },
            "entry fault before first store");
        var missing = Input.Field(1, "A", Null);
        var nil = pick.Evaluate(missing, Ref(1), Int(4));
        var overflow = pick.Evaluate(Input.Field(2, "Value", Int(int.MaxValue)), Ref(1), Int(4));
        Require(nil.Exception == nameof(NullReferenceException) && nil.Effects.Length == 2 &&
            nil.ControlDependencies.Contains(Field(1, "A")) && nil.After.Int32Field(1, "Mark") == 7 &&
            overflow.Exception == nameof(OverflowException) && overflow.Effects.Length == 3 &&
            overflow.ControlDependencies.Contains(Field(2, "Value")) && overflow.After.Int32Field(1, "Mark") == 7,
            "wrong committed prefix");
        Require(pick.InferPrecondition(HeapProperty.NoException,
            new HeapDomain(missing, [Ref(1), Int(0)], Argument(1))).Verdict == Verdict.Unknown,
            "a concrete selector cannot stand for every Int32");
    }

    private static void Ordinary(AnalysisSession session)
    {
        var select = session.AnalyzeHeap("Ops.Select");
        // The default returns a constant. The only read and write are in different table arms.
        Require(select.AnalyzeEffects() is { Complete: true, NoExternalRead: Verdict.Unknown,
            NoExternalWrite: Verdict.Unknown, NoEscape: Verdict.Proved } &&
            select.Evaluate(Input, Ref(1), Int(1)).ReturnDependencies.SequenceEqual([Field(1, "Mark")]) &&
            select.Evaluate(Input, Null, Int(-1)).ReturnValue == Int(29), select.Reason ?? "switch effects");
        var publish = session.AnalyzeHeap("Ops.Publish");
        var effects = publish.AnalyzeEffects();
        Require(effects is { Complete: true, NoEscape: Verdict.Unknown, NoExternalWrite: Verdict.Proved } &&
            publish.Evaluate(Input, Ref(1), Int(2)).ReturnValue == Ref(5) &&
            publish.Evaluate(Input, Ref(1), Int(-1)).ReturnValue == Null &&
            publish.AnalyzeEffects(new(checked((int)effects.Work - 1))) is
                { Complete: false, NoEscape: Verdict.Unknown, NoExternalWrite: Verdict.Unknown },
            effects.Reason ?? "publication through a single case, or partial proof at work limit");
        var via = session.AnalyzeHeap("Ops.Via").Evaluate(Input, Ref(1));
        Require(via.ReturnValue == Int(19) && via.After.Int32Field(1, "Mark") == 17 &&
            via.ControlDependencies.Contains(Field(1, "Tag")), "selector origin through a call");
    }

    private static void CheckTable(byte[] image)
    {
        using var pe = new PEReader(new MemoryStream(image));
        var md = pe.GetMetadataReader();
        var d = md.TypeDefinitions.Single(h => md.StringComparer.Equals(md.GetTypeDefinition(h).Name, "D"));
        var pick = md.GetTypeDefinition(d).GetMethods().Select(md.GetMethodDefinition)
            .Single(m => md.StringComparer.Equals(m.Name, "Pick"));
        var il = pe.GetMethodBody(pick.RelativeVirtualAddress).GetILBytes()!;
        int op = Array.IndexOf(il, (byte)0x45);
        int Word(int offset) => BinaryPrimitives.ReadInt32LittleEndian(il.AsSpan(op + 1 + offset * 4));
        Require(op >= 0 && Word(0) == 8 && Word(2) == Word(6) && Word(1) != Word(2), "changed switch fixture");
    }

    private static byte[] Emit(string text, OptimizationLevel level)
    {
        var source = CSharpCompilation.Create("Switches", [CSharpSyntaxTree.ParseText(text)],
            [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: level, deterministic: true));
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
