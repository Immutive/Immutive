using System.Security.Cryptography;
using Immutive.SemanticsAnalysis;
using static Immutive.SemanticsAnalysis.HeapLocation;
using static Immutive.SemanticsAnalysis.HeapValue;

internal static class HeapImageSdkChecks
{
    private const string Caller = "2aa6967987b536528e2711f97d79e785123333176869d5d88296898ec712f7f2";
    private const string Lib = "26edbcba1cfee05ac666312df9d0f7f1184878b6a8a665d676c5eedd3bc1dc70";
    private const string Node = "Microsoft.CodeAnalysis.SyntaxNode";
    private const string Syntax = "Microsoft.CodeAnalysis.CSharp.CSharpSyntaxNode";
    private const string Block = "Microsoft.CodeAnalysis.CSharp.Syntax.BlockSyntax";
    private const string Internal = "Microsoft.CodeAnalysis.CSharp.Syntax.InternalSyntax.";
    private const string Getter = Syntax + ".get_Parent(this " + Syntax + ")";
    private const string Parent = Node + ".get_Parent(this " + Node + ")";
    private const string Old = Internal + "LanguageParser.GetOldParent(" + Syntax + ")";
    private const string Read = Parent + " IL_0001";

    // SDK 10.0.405 dotnet-format. MemberRef 0A0003FD (20001280B1) names the
    // public getter 06001BE1 (2000128B18). That token in the caller instead
    // denotes ForEachStatementInfo.get_GetEnumeratorMethod.
    internal static void CheckSdk(byte[] caller, byte[] lib)
    {
        Require(Convert.ToHexStringLower(SHA256.HashData(caller)) == Caller &&
            Convert.ToHexStringLower(SHA256.HashData(lib)) == Lib, "unexpected SDK images");
        var session = new AnalysisSession(implementation: caller, heapDependency: lib);
        Require(new AnalysisSession(implementation: lib).BindHeapMethod(Parent).DefinitionToken == 0x06001BE1 &&
            session.BindHeapMethod(Getter).DefinitionToken == 0x0600353A, "SDK getter bindings");
        var getter = session.AnalyzeHeapOn(Getter, Block);
        Require(getter is { Complete: true, IsInstance: true, RuntimeReceiverType: Block, DefinitionToken: 0x0600353A,
            ResultType: Syntax, RequiredInitializations.IsEmpty: true } && getter.Parameters.SequenceEqual([Syntax]) &&
            getter.Dependencies.Contains(new(Block, Caller, EvidenceKind.ImplementationType)), getter.Reason ?? Getter);
        CheckEvidence(getter);

        // 027BF10B00042A reads FieldDef 04000BF1. Include a self-reference
        // to check identity in the typed model, independent of construction.
        const string field = Node + "._parent";
        var location = Field(1, field);
        var state = new HeapState().Object(1, Block).Object(2, Block);
        foreach (var value in new[] { Null, Ref(1), Ref(2) })
        {
            var r = getter.Evaluate(state.Field(1, field, value), Ref(1));
            Require(r.Outcome == HeapOutcome.Returned && r.ReturnValue == value && r.Allocated.IsEmpty &&
                r.Effects is [{ External: true, Write: false, Site: Read } read] && read.Value == value &&
                read.Location == location && read.DataDependencies.SequenceEqual([location]) &&
                r.ReturnDependencies.SequenceEqual([location]) &&
                r.ControlDependencies.ToHashSet().SetEquals([Argument(0), location]), r.Reason ?? "parent identity");
        }
        Require(getter.Evaluate(state, Null) is { Exception: nameof(NullReferenceException), Effects.IsEmpty: true } &&
            getter.Evaluate(state.Object(3, "Missing").Field(1, field, Ref(3)), Ref(1)).Outcome == HeapOutcome.Unknown &&
            session.AnalyzeHeap(Getter).Evaluate(state.Field(1, field, Null), Ref(1)).Outcome == HeapOutcome.Unknown,
            "null receiver, missing class or unproven subtype");

        // 022D02142A026F3A3500062A returns null before the callvirt.
        var old = session.AnalyzeHeapAssumingInitializedTypes(Old);
        var premise = new TypeInitialization(
            "Microsoft.CodeAnalysis.CSharp, Version=5.9.0.0, Culture=neutral, PublicKeyToken=31bf3856ad364e35",
            Internal + "SyntaxParser", Caller);
        Require(old is { Complete: true, DefinitionToken: 0x06005710, IsInstance: false, ResultType: Syntax } &&
            old.Parameters.SequenceEqual([Syntax]) && old.RequiredInitializations.SequenceEqual([premise]) &&
            old.Dependencies.Contains(new(premise.TypeName + ".cctor", Caller, EvidenceKind.AssumedInitialization)) &&
            !session.AnalyzeHeap(Old).Complete, old.Reason ?? Old);
        CheckEvidence(old);
        var skipped = old.Evaluate(new HeapState(), Null);
        Require(skipped.Outcome == HeapOutcome.Returned && skipped.ReturnValue == Null && skipped.Effects.IsEmpty &&
            skipped.ReturnDependencies.IsEmpty && skipped.ControlDependencies.SequenceEqual([Argument(0)]),
            skipped.Reason ?? "null GetOldParent");
        const string fieldDeclaration = "Microsoft.CodeAnalysis.CSharp.Symbols.SourceMemberFieldSymbolFromDeclarator." +
            "GetFieldDeclaration(" + Syntax + ")";
        var declaration = session.AnalyzeHeapAssumingInitializedTypes(fieldDeclaration);
        Require(declaration.DefinitionToken == 0x060081DD && declaration.RequiredInitializations.SequenceEqual(
            [premise with { TypeName = "Microsoft.CodeAnalysis.CSharp.Symbol" }]) &&
            declaration.Evaluate(new(), Null) is { Exception: nameof(NullReferenceException), Effects.IsEmpty: true } &&
            declaration.AnalyzeEffects() is { NoExternalWrite: Verdict.Proved, NoEscape: Verdict.Proved } &&
            declaration.Dependencies.Contains(new(Parent, Lib, EvidenceKind.IL)),
            declaration.Reason ?? fieldDeclaration);
        var path = declaration.AnalyzeReadPaths();
        var parentField = new HeapField(Node, "_parent");
        Require(path.Complete && path.RequiredInitializations.SequenceEqual(declaration.RequiredInitializations) &&
            path.ReturnPath.Argument == 0 && path.ReturnPath.Fields.SequenceEqual([parentField, parentField]) &&
            path.Reads.Select(r => r.Site).SequenceEqual([Read, Read]) &&
            path.Conditions.Select(c => (c.ReadsBefore, c.TargetType, c.Site)).SequenceEqual([
                (0, (string?)null, fieldDeclaration + " IL_0001"),
                (1, Syntax, Getter + " IL_0006"),
                (1, null, fieldDeclaration + " IL_0006"),
                (2, Syntax, Getter + " IL_0006"),
                (2, "Microsoft.CodeAnalysis.CSharp.Syntax.BaseFieldDeclarationSyntax", fieldDeclaration + " IL_000b")
            ]) && !old.AnalyzeReadPaths().Complete, "ordered parent checks across images");
        CheckQueryClause(session);
        Console.WriteLine("Passed SDK parent reads across images and three new static translations.");
    }

    private static void CheckQueryClause(AnalysisSession session)
    {
        // 026F30170006252D0726026F2B1700062A. The second getter only runs if
        // the first returned null. No foreign code runs, the base type matters.
        const string type = "Microsoft.CodeAnalysis.CSharp.BoundQueryClause";
        const string first = "<UnoptimizedForm>k__BackingField", second = "<Value>k__BackingField";
        var method = session.AnalyzeHeap("Microsoft.CodeAnalysis.CSharp.MemberSemanticModel.GetQueryClauseValue");
        Require(method.DefinitionToken == 0x06001C73 &&
            method.Dependencies.Contains(new("Microsoft.CodeAnalysis.SemanticModel", Lib, EvidenceKind.ImplementationType)) &&
            method.Dependencies.Count(d => d.Kind == EvidenceKind.IL && d.Version == Caller) == 3 &&
            method.AnalyzeEffects() is { NoExternalWrite: Verdict.Proved, NoEscape: Verdict.Proved } &&
            method.Evaluate(new(), Null) is { Exception: nameof(NullReferenceException), Effects.IsEmpty: true },
            method.Reason ?? method.Method);
        var state = new HeapState().Object(1, type).Object(2, type).Field(1, second, Ref(2));
        var hit = method.Evaluate(state.Field(1, first, Ref(1)), Ref(1));
        var miss = method.Evaluate(state.Field(1, first, Null), Ref(1));
        Require(hit.ReturnValue == Ref(1) && hit.Effects.Length == 1 &&
            hit.ReturnDependencies.SequenceEqual([Field(1, first)]) &&
            miss.ReturnValue == Ref(2) && miss.Effects.Select(e => e.Location)
                .SequenceEqual([Field(1, first), Field(1, second)]) &&
            miss.ReturnDependencies.SequenceEqual([Field(1, second)]) &&
            miss.ControlDependencies.Contains(Field(1, first)), "query clause short circuit");
    }

    private static void CheckEvidence(HeapSummary s)
    {
        var methods = new HashSet<Dependency> { new(Getter, Caller, EvidenceKind.IL), new(Parent, Lib, EvidenceKind.IL) };
        if (!s.IsInstance) methods.Add(new(Old, Caller, EvidenceKind.IL));
        var effects = s.AnalyzeEffects();
        Require(methods.SetEquals(effects.Dependencies.Where(d => d.Kind == EvidenceKind.IL)) &&
            effects is { Complete: true, NoExternalRead: Verdict.Unknown, NoExternalWrite: Verdict.Proved,
                NoEscape: Verdict.Proved, PossibleExternalReads: [{ Method: Parent, Site: Read }] },
            effects.Reason ?? "SDK parent evidence for " + s.Method);
    }

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }
}
