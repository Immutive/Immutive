using Immutive.SemanticsAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using static Immutive.SemanticsAnalysis.HeapLocation;
using static Immutive.SemanticsAnalysis.HeapValue;

internal static class HeapCastChecks
{
    // Child and Other in the signatures put both ancestry chains in the linked schema.
    private const string Code = """
        class Node { public Node Link; }
        abstract class Item : Node { }
        class Holder : Item { public int Value; }
        class Child : Holder { }
        class Other : Node { }
        namespace Sibling { class Holder : Node { } }
        class Cold : Node { static Cold() { } }
        class Generic<T> : Node { }
        interface ITag { }
        static class Ops
        {
            static Item Try(Node x, Child c, Other o) => x as Item;
            static Holder Cast(Node x, Child c, Other o) => (Holder)x;
            static Node Fetch(Node x) => ((Holder)x).Link;
            static int Put(Node x, Holder h, Child c, Other o, int n)
            {
                h.Value = 7;
                ((Holder)x).Value = n;
                return h.Value;
            }
            static void Publish(Node x, Child c, Other o)
            {
                Holder target = x.Link as Holder;
                if (target != null) target.Link = new Node();
            }
            static Node Different(Node x, Sibling.Holder sibling) => x as Holder;
            static Node Initialized(Node x) => x as Cold;
            static bool Interface(Node x) => x is ITag;
            static bool GenericTarget(Node x) => x is Generic<int>;
            static bool External(Node x) => (object)x is System.Exception;
        }
        """;

    private static readonly HeapState Input = new HeapState().Object(1, "Holder").Field(1, "Value", Int(4))
        .Object(2, "Child").Field(2, "Holder.Value", Int(5)).Object(3, "Other").Object(4, "Node");

    internal static void Run()
    {
        foreach (var level in new[] { OptimizationLevel.Debug, OptimizationLevel.Release })
        {
            var session = new AnalysisSession(implementation: Emit(Code, level));
            var probe = session.AnalyzeHeap("Ops.Try");
            var cast = session.AnalyzeHeap("Ops.Cast");
            foreach (var x in new[] { Null, Ref(1), Ref(2), Ref(3) })
            {
                bool compatible = x == Ref(1) || x == Ref(2);
                var test = probe.Evaluate(Input, x, Null, Null);
                Require(test.ReturnValue == (compatible ? x : Null) &&
                    test.ReturnDependencies.SequenceEqual([Argument(0)]), probe.Reason ?? "isinst provenance");
                var r = cast.Evaluate(Input, x, Null, Null);
                Require(compatible || x == Null
                    ? r.ReturnValue == x && r.ReturnDependencies.SequenceEqual([Argument(0)])
                    : r.Exception == nameof(InvalidCastException) && r.ControlDependencies.Contains(Argument(0)),
                    cast.Reason ?? "castclass identity or fault");
            }
            Require(probe.Evaluate(Input.Object(5, "Item"), Ref(5), Null, Null).Outcome == HeapOutcome.Unknown,
                "abstract class cannot be a runtime instance");

            var sameName = session.AnalyzeHeap("Ops.Different");
            var family = Input.Object(5, "Sibling.Holder").Object(6, "Missing");
            Require(sameName.Evaluate(family, Ref(5), Null).ReturnValue == Null &&
                sameName.Evaluate(family, Ref(1), Null).ReturnValue == Ref(1) &&
                sameName.Evaluate(family, Ref(6), Null).Outcome == HeapOutcome.Unknown &&
                cast.Evaluate(family, Ref(6), Null, Null).Outcome == HeapOutcome.Unknown &&
                cast.Evaluate(family, [Ref(2), Null, Null], new(WorkLimit: 1)).Outcome == HeapOutcome.Unknown,
                "class identity, incomplete hierarchy and budget");
            var initialized = session.AnalyzeHeapAssumingInitializedTypes("Ops.Initialized");
            Require(initialized.RequiredInitialization?.TypeName == "Cold" &&
                initialized.Evaluate(Input, Null).ReturnValue == Null &&
                !session.AnalyzeHeap("Ops.Initialized").Complete, "cast target lost initialization premise");

            // The cast is the only route to this read in the points-to model.
            var fetch = session.AnalyzeHeap("Ops.Fetch");
            Require(fetch.AnalyzeEffects() is { Complete: true, NoExternalRead: Verdict.Unknown,
                NoExternalWrite: Verdict.Proved } && fetch.Evaluate(Input.Field(1, "Node.Link", Ref(1)), Ref(1))
                .ReturnDependencies.SequenceEqual([Field(1, "Node.Link")]), fetch.Reason ?? "castclass points-to");

            var put = session.AnalyzeHeap("Ops.Put");
            var alias = put.Evaluate(Input, Ref(1), Ref(1), Null, Null, Int(43));
            var distinct = put.Evaluate(Input, Ref(2), Ref(1), Null, Null, Int(43));
            Require(alias.ReturnValue == Int(43) && alias.ReturnDependencies.SequenceEqual([Argument(4)]) &&
                distinct.ReturnValue == Int(7) && distinct.After.Int32Field(2, "Holder.Value") == 43,
                put.Reason ?? "cast retains alias and declaring field");
            foreach (var (x, fault) in new[] { (Null, nameof(NullReferenceException)), (Ref(3), nameof(InvalidCastException)) })
            {
                var r = put.Evaluate(Input, x, Ref(1), Null, Null, Int(43));
                Require(r.Exception == fault && r.FaultSite != null && r.ControlDependencies.Contains(Argument(0)) &&
                    r.Effects is [{ Write: true } first] && first.Location == Field(1, "Value") &&
                    r.After.Int32Field(1, "Value") == 7, "effect before " + fault);
            }

            var publish = session.AnalyzeHeap("Ops.Publish");
            var link = Field(4, "Link");
            var yes = publish.Evaluate(Input.Field(4, "Link", Ref(2)), Ref(4), Null, Null);
            var no = publish.Evaluate(Input.Field(4, "Link", Ref(3)), Ref(4), Null, Null);
            Require(yes.Escaped is [var fresh] && yes.After.ReferenceField(2, "Node.Link") == Ref(fresh) &&
                no.Outcome == HeapOutcome.Returned && no.Allocated.IsEmpty && no.Effects is [{ Write: false }] &&
                yes.ControlDependencies.Contains(link) && no.ControlDependencies.Contains(link),
                publish.Reason ?? "type guard, publication and control origin");
            Require(publish.AnalyzeEffects() is { Complete: true, NoExternalWrite: Verdict.Unknown,
                NoEscape: Verdict.Unknown } && cast.AnalyzeEffects().NoExternalWrite == Verdict.Proved,
                "preserve possible target points through isinst");
            foreach (string name in new[] { "Interface", "GenericTarget", "External" })
                Require(!session.AnalyzeHeap("Ops." + name).Complete, "unsupported type operand " + name);

            // Identical method and operand names. Only the runtime class's base changed.
            byte[] changed = Emit(Code.Replace("Other : Node", "Other : Holder"), level);
            foreach (var next in new[] { session.Update(implementation: changed), new AnalysisSession(implementation: changed) })
                Require(next.AnalyzeHeap("Ops.Cast").Evaluate(Input, Ref(3), Null, Null).ReturnValue == Ref(3) &&
                    next.AnalyzeHeap("Ops.Try").Evaluate(Input, Ref(3), Null, Null).ReturnValue == Ref(3), "stale cast");
            Require(cast.Evaluate(Input, Ref(3), Null, Null).Exception == nameof(InvalidCastException), "old image changed");
        }
        Console.WriteLine("Passed IL cast identity, type guards, exception prefixes, escape and image replacement.");
    }

    private static byte[] Emit(string code, OptimizationLevel level)
    {
        var source = CSharpCompilation.Create("Casts", [CSharpSyntaxTree.ParseText(code)],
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
