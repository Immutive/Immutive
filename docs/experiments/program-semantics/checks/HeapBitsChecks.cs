using System.Security.Cryptography;
using Immutive.SemanticsAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using static Immutive.SemanticsAnalysis.HeapValue;

internal static class HeapBitsChecks
{
    private const string Code = """
        namespace Flags;
        public abstract class Node
        {
            private enum State : short { Done = 1 }
            private enum Index : ushort { }
            private enum Tag : byte { }
            private enum Delta : sbyte { }
            private enum Word : uint { }
            private enum Wide : long { }
            private State state;
            private Index index;
            private Tag tag;
            private Delta delta;
            private Word word;
            private Wide wide;
            private bool enabled;

            public bool Done => (state & State.Done) != 0;
            public bool Enabled => enabled;
            public bool High => (uint)word > 3u;
            public int Extend => (int)state;
            public int Combine => ((int)tag | 256) ^ ((int)index & 32769);
            public int Offset => (int)delta;
            public bool Via() => Done;
            public int log;
            public bool Skip(int n) { log = 1; return n == 0 || Enabled; }
            public bool NotNull(Node other) => other != null;
            public static bool Two(int n) => n == 2;
            public int Accept(Other sibling, Child child) => 9;
            public void Write() { state = State.Done; }
            public bool TooWide => wide != 0;
            public virtual bool Open => enabled;
            public static int Static() => 1;
        }
        public class Leaf : Node { public int state; }
        public sealed class Other : Node { }
        public sealed class Child : Leaf { }
        public class Cold : Node { static Cold() { } }
        public class Blocked : Cold { }
        public class Foreign { }
        """;

    private const string Leaf = "Flags.Leaf";
    private const string Done = "Flags.Node.get_Done(this Flags.Node)";
    private const string State = "Flags.Node.state";

    internal static void Run()
    {
        foreach (var level in new[] { OptimizationLevel.Debug, OptimizationLevel.Release })
        {
            var source = CSharpCompilation.Create("Bits", [CSharpSyntaxTree.ParseText(Code)],
                [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: level, deterministic: true));
            using var stream = new MemoryStream();
            var result = source.Emit(stream);
            Require(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
            var image = stream.ToArray();
            var session = new AnalysisSession(implementation: image);
            CheckDeclaration();
            CheckReceiver(session);
            CheckValues(session);
            CheckSkippedCall(session, level);
            CheckDeclaration();

            void CheckDeclaration()
            {
                var open = session.AnalyzeHeap(Done);
                var state = new HeapState().Object(1, Leaf).Field(1, State, Int(1));
                Require(open is { Complete: true, RuntimeReceiverType: null } &&
                    open.Evaluate(state, Ref(1)).Outcome == HeapOutcome.Unknown, "exact receiver evidence must stay local");
            }

            foreach (var invalid in new[] { new AnalysisSession(source), new AnalysisSession(source, image),
                new AnalysisSession(implementation: image, options: new(WorkLimit: 1)) })
                Unknown(invalid.AnalyzeHeapOn(Done, Leaf));
        }
        Console.WriteLine("Passed exact receivers, Boolean fields, enum ranges and unsigned comparisons.");
    }

    private static void CheckReceiver(AnalysisSession session)
    {
        var done = session.AnalyzeHeapOn(Done, Leaf);
        Require(done is { Complete: true, RuntimeReceiverType: Leaf, IsInstance: true, ResultType: "bool" } &&
            done.Parameters.SequenceEqual(["Flags.Node"]) && done.Method == Done, done.Reason ?? "selected receiver");
        var input = new HeapState().Object(1, Leaf).Field(1, State, Int(-1)).Field(1, "state", Int(0))
            .Object(2, "Flags.Other").Field(2, State, Int(0));
        Require(done.Evaluate(input, Null) is { Exception: nameof(NullReferenceException), Effects.IsEmpty: true },
            "null entry");
        var via = session.AnalyzeHeapOn("Flags.Node.Via(this Flags.Node)", Leaf);
        Require(via.Evaluate(input, Ref(1)).ReturnValue == Int(1) &&
            via.Dependencies.Any(d => d.Method == Done), via.Reason ?? "getter through ordinary method");
        var other = session.AnalyzeHeapOn(Done, "Flags.Other");
        Require(other.RuntimeReceiverType == "Flags.Other" && other.Evaluate(input, Ref(2)).ReturnValue == Int(0) &&
            other.Evaluate(input, Ref(1)).Outcome == HeapOutcome.Unknown &&
            done.Evaluate(input, Ref(1)).ReturnValue == Int(1) &&
            done.Evaluate(input, Ref(2)).Outcome == HeapOutcome.Unknown, "receiver cache crossed contexts");

        // Both alternatives are known subclasses of Node inside the same linked schema.
        // Mere assignability would accept the sibling and the more derived Child.
        var accept = session.AnalyzeHeapOn("Flags.Node.Accept(this Flags.Node,Flags.Other,Flags.Child)", Leaf);
        var family = input.Object(3, "Flags.Child");
        Require(accept.Evaluate(family, Ref(1), Ref(2), Ref(3)).ReturnValue == Int(9) &&
            accept.Evaluate(family, Ref(2), Ref(2), Ref(3)).Outcome == HeapOutcome.Unknown &&
            accept.Evaluate(family, Ref(3), Ref(2), Ref(3)).Outcome == HeapOutcome.Unknown,
            accept.Reason ?? "slot zero must have the selected runtime type");
        foreach (string invalid in new[] { "Flags.Node", "Flags.Foreign", "Flags.Unknown", "Flags.Cold", "Flags.Blocked" })
            Unknown(session.AnalyzeHeapOn(Done, invalid));
        foreach (string member in new[] { "Write", "get_TooWide", "get_Open" })
            Unknown(session.AnalyzeHeapOn($"Flags.Node.{member}(this Flags.Node)", Leaf));
        Unknown(session.AnalyzeHeapOn("Flags.Node.Static()", Leaf));
    }

    private static void CheckValues(AnalysisSession session)
    {
        HeapSummary Getter(string property)
        {
            var s = session.AnalyzeHeapOn($"Flags.Node.get_{property}(this Flags.Node)", Leaf);
            Require(s.Complete, s.Reason ?? property);
            return s;
        }

        var start = new HeapState().Object(1, Leaf);
        foreach (var (property, name, min, max) in new[] { ("Extend", State, -32768, 32767),
            ("Offset", "Flags.Node.delta", -128, 127), ("Enabled", "Flags.Node.enabled", 0, 1) })
        {
            var get = Getter(property);
            Require(get.ResultType == (property == "Enabled" ? "bool" : "int"), "field result type");
            foreach (int value in new[] { min - 1, min, 0, max, max + 1 })
            {
                var r = get.Evaluate(start.Field(1, name, Int(value)), Ref(1));
                Require(value < min || value > max ? r.Outcome == HeapOutcome.Unknown : r.ReturnValue == Int(value),
                    property + " range");
            }
            var domain = new HeapDomain(start.Field(1, name, Int(0)), [Ref(1)], HeapLocation.Field(1, name));
            Require(get.InferPrecondition(HeapProperty.NoException, domain).Verdict == Verdict.Unknown,
                "cannot quantify a narrow slot as Int32");
        }

        var nonNull = session.AnalyzeHeapOn("Flags.Node.NotNull(this Flags.Node,Flags.Node)", Leaf);
        foreach (var item in new[] { Ref(1), Null })
            Require(nonNull.Evaluate(start, Ref(1), item).ReturnValue == Int(item == Null ? 0 : 1),
                "cgt.un against null");

        var combine = Getter("Combine");
        foreach (int tag in new[] { -1, 0, 1, 254, 255, 256 })
        foreach (int index in new[] { -1, 0, 32768, 65535, 65536 })
        {
            var r = combine.Evaluate(start.Field(1, "Flags.Node.tag", Int(tag))
                .Field(1, "Flags.Node.index", Int(index)), Ref(1));
            Require(tag is < 0 or > 255 || index is < 0 or > 65535 ? r.Outcome == HeapOutcome.Unknown :
                r.ReturnValue == Int((tag | 256) ^ (index & 32769)) && r.ReturnDependencies.ToHashSet().SetEquals(
                    [HeapLocation.Field(1, "Flags.Node.tag"), HeapLocation.Field(1, "Flags.Node.index")]), "mixed bits");
        }

        // cgt.un must compare high-bit patterns as unsigned even with a nonzero right operand.
        var high = Getter("High");
        foreach (int raw in new[] { int.MinValue, -1, 0, 3, 4, int.MaxValue })
            Require(high.Evaluate(start.Field(1, "Flags.Node.word", Int(raw)), Ref(1)).ReturnValue ==
                Int(unchecked((uint)raw) > 3u ? 1 : 0), "unsigned ordering");
    }

    private static void CheckSkippedCall(AnalysisSession session, OptimizationLevel level)
    {
        // A skipped call still constrains what a valid input can be. Without
        // preflight the filter could produce a Boolean counterexample of 2.
        var skip = session.AnalyzeHeapOn("Flags.Node.Skip(this Flags.Node,int)", Leaf);
        // Debug merges two paths at a Boolean store. The reader requires
        // a single fallthrough producer before a Boolean spill.
        if (level == OptimizationLevel.Debug) { Unknown(skip); return; }
        var start = new HeapState().Object(1, Leaf);
        var filter = new HeapInputFilter(session.AnalyzePredicate("Flags.Node.Two"));
        var heap = start.Field(1, "Flags.Node.enabled", Int(0)).Field(1, "Flags.Node.log", Int(0));
        var selected = new HeapDomain(heap, [Ref(1), Int(0)], HeapLocation.Field(1, "Flags.Node.enabled"));
        Require(skip.Complete && skip.Evaluate(heap, Ref(1), Int(0)).ReturnValue == Int(1), skip.Reason ?? "short circuit");
        Require(skip.InferPrecondition(HeapProperty.NoExternalWrite, selected, filter: filter) is
            { Verdict: Verdict.Unknown, Counterexample: null }, "unread Boolean witness");
        Require(skip.InferPrecondition(HeapProperty.NoExternalWrite,
            selected with { Variable = HeapLocation.Field(1, "Flags.Node.log") }, filter: filter) is
            { Verdict: Verdict.Refuted, Counterexample: 2 }, "unrelated Int32 witness");
    }

    // SDK 10.0.405 dotnet-format. FieldDef 04000625 has type BoundNodeAttributes
    // (02000786, value__ is Int16). The HasErrors constant is 1. All bit patterns
    // are checked in the typed model, irrespective of constructor reachability.
    internal static void CheckSdk(byte[] image)
    {
        const string owner = "Microsoft.CodeAnalysis.CSharp.BoundNode";
        const string receiver = "Microsoft.CodeAnalysis.CSharp.BoundDefaultLiteral";
        const string key = owner + ".get_HasErrors(this " + owner + ")";
        const string field = owner + "._attributes";
        Require(Convert.ToHexStringLower(SHA256.HashData(image)) ==
            "2aa6967987b536528e2711f97d79e785123333176869d5d88296898ec712f7f2", "unexpected Roslyn image");
        var session = new AnalysisSession(implementation: image);
        var getter = session.AnalyzeHeapOn(key, receiver);
        Require(getter is { Complete: true, ResultType: "bool", RuntimeReceiverType: receiver,
            DefinitionToken: 0x06001234 } && getter.RequiredInitializations.IsEmpty, getter.Reason ?? "SDK getter");
        var effects = getter.AnalyzeEffects();
        Require(effects is { NoExternalRead: Verdict.Unknown, NoExternalWrite: Verdict.Proved,
            NoEscape: Verdict.Proved } && effects.PossibleExternalReads.Single().Method == key, "SDK effects");
        var start = new HeapState().Object(1, receiver);
        var location = HeapLocation.Field(1, field);
        for (int bits = short.MinValue; bits <= short.MaxValue; bits++)
        {
            var r = getter.Evaluate(start.Field(1, field, Int(bits)), Ref(1));
            if (r.Outcome != HeapOutcome.Returned || r.ReturnValue != Int(bits % 2 == 0 ? 0 : 1) ||
                r.Effects is not [{ Write: false, External: true } read] || read.Location != location ||
                read.Value != Int(bits) || r.ReturnDependencies is not [var origin] || origin != location)
                throw new InvalidOperationException($"BoundNode.HasErrors({bits}) {r.Reason}");
        }
        Require(getter.Evaluate(start, Null).Exception == nameof(NullReferenceException), "SDK null invocation");
        var declaration = session.AnalyzeHeap(key);
        Require(declaration.AnalyzeEffects().NoExternalWrite == Verdict.Proved &&
            declaration.Evaluate(start.Field(1, field, Int(1)), Ref(1)).Outcome == HeapOutcome.Unknown,
            "known declaration, missing receiver evidence");
        Console.WriteLine("SDK BoundNode.HasErrors matched all 65,536 Int16 inputs on BoundDefaultLiteral.");
    }

    private static void Unknown(HeapSummary s) => Require(!s.Complete && !string.IsNullOrEmpty(s.Reason) &&
        s.AnalyzeEffects().NoExternalWrite == Verdict.Unknown, "unexpected support " + s.Method);

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }
}
