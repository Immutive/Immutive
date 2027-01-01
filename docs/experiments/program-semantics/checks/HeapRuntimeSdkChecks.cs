using Immutive.SemanticsAnalysis;
using static Immutive.SemanticsAnalysis.HeapLocation;
using static Immutive.SemanticsAnalysis.HeapValue;

internal static class HeapRuntimeSdkChecks
{
    // SDK images pinned by HeapImageSdkChecks. Typed test heaps, independent
    // of constructor reachability. Neither parent link is a CSharp field.
    internal static void CheckSdk(byte[] caller, byte[] lib)
    {
        const string ns = "Microsoft.CodeAnalysis.CSharp.";
        const string syntax = ns + "CSharpSyntaxNode";
        const string old = ns + "Syntax.InternalSyntax.LanguageParser.GetOldParent(" + syntax + ")";
        const string method = ns + "Symbols.SourceMemberFieldSymbolFromDeclarator.GetFieldDeclaration(" + syntax + ")";
        const string child = ns + "Syntax.VariableDeclaratorSyntax", parent = ns + "Syntax.VariableDeclarationSyntax";
        const string field = ns + "Syntax.FieldDeclarationSyntax", local = ns + "Syntax.LocalDeclarationStatementSyntax";
        const string link = "Microsoft.CodeAnalysis.SyntaxNode._parent";
        var first = Field(1, link);
        var second = Field(2, link);
        var state = new HeapState().Object(1, child).Object(2, parent).Object(3, field).Object(4, local)
            .Field(1, link, Ref(2)).Field(2, link, Ref(3));
        var session = new AnalysisSession(implementation: caller, heapDependency: lib);
        var original = session.AnalyzeHeapAssumingInitializedTypes(method);
        var paths = original.AnalyzeReadPaths();
        Require(paths.Complete && paths.Conditions.Length == 5, paths.Reason ?? method);

        // 06005710 takes the non-null branch and invokes 0600353A.
        var parser = session.AnalyzeHeapAssumingInitializedTypes(old, runtimeTypes: [child, parent, field]);
        foreach (int i in new[] { 1, 2 })
        {
            var r = parser.Evaluate(state, Ref(i));
            Require(r.ReturnValue == Ref(i + 1) && r.Effects is [{ External: true, Write: false } read] &&
                read.Location == Field(i, link) && r.ReturnDependencies.SequenceEqual([read.Location]),
                r.Reason ?? old);
        }
        const string getter = syntax + ".get_Parent(this " + syntax + ")";
        var exact = session.AnalyzeHeapOn(getter, child, runtimeTypes: [parent, field]);
        Require(exact.Evaluate(state, Ref(1)).ReturnValue == Ref(2) &&
            exact.Evaluate(state, Ref(2)).Outcome == HeapOutcome.Unknown &&
            session.AnalyzeHeapOn(getter, child).Evaluate(state, Ref(1)).Outcome == HeapOutcome.Unknown,
            exact.Reason ?? "extra runtime types must not relax the receiver");

        // 060081DD calls the same getter twice. The final cast at IL_000b
        // accepts 02000384 via 02000297. 020002A8 instead derives from 02000356.
        var full = session.AnalyzeHeapAssumingInitializedTypes(method, runtimeTypes: [child, parent, field, local]);
        Require(full.RequiredInitializations.SequenceEqual(original.RequiredInitializations), full.Reason ?? method);
        foreach (var value in new[] { Ref(3), Null, Ref(4) })
        {
            var r = full.Evaluate(state.Field(2, link, value), Ref(1));
            Require(r.Effects.Select(e => e.Location).SequenceEqual([first, second]) &&
                r.Effects.Select(e => e.Site).SequenceEqual(paths.Reads.Select(e => e.Site)) &&
                r.Effects.All(e => e.External && !e.Write) &&
                r.ControlDependencies.ToHashSet().SetEquals([Argument(0), first, second]), r.Reason ?? "parent reads");
            if (value == Ref(4)) Fault(r, 4, nameof(InvalidCastException));
            else Require(r.Outcome == HeapOutcome.Returned && r.ReturnValue == value &&
                r.ReturnDependencies.SequenceEqual([second]), "grandparent identity");
        }
        Fault(full.Evaluate(state, Null), 0, nameof(NullReferenceException));
        Fault(full.Evaluate(state.Field(1, link, Null), Ref(1)), 2, nameof(NullReferenceException));

        var partial = session.AnalyzeHeapAssumingInitializedTypes(method, runtimeTypes: [child, parent, field]);
        Require(partial.Evaluate(state, Ref(1)).ReturnValue == Ref(3) &&
            partial.Evaluate(state.Field(2, link, Ref(4)), Ref(1)) is { Outcome: HeapOutcome.Unknown, Exception: null } &&
            original.Evaluate(state, Ref(1)).Outcome == HeapOutcome.Unknown &&
            session.AnalyzeHeapAssumingInitializedTypes(method).Evaluate(state, Ref(1)).Outcome == HeapOutcome.Unknown &&
            session.AnalyzeHeapAssumingInitializedTypes(old).Evaluate(state, Ref(1)).Outcome == HeapOutcome.Unknown,
            "runtime class evidence leaked between queries");
        Console.WriteLine("Passed SDK parent chains, cast and null faults, and incomplete runtime type evidence.");

        void Fault(HeapResult r, int index, string exception)
        {
            var condition = paths.Conditions[index];
            Require(r.Outcome == HeapOutcome.Threw && r.Exception == exception && condition.Exception == exception &&
                r.FaultSite == condition.Site && r.Effects.Length == condition.ReadsBefore &&
                r.Effects.Select(e => e.Location).SequenceEqual(new[] { first, second }.Take(condition.ReadsBefore)),
                r.Reason ?? condition.Site);
        }
    }

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }
}
