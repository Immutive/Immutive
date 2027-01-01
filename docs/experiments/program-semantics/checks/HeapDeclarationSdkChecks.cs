using System.Security.Cryptography;
using Immutive.SemanticsAnalysis;
using static Immutive.SemanticsAnalysis.HeapLocation;
using static Immutive.SemanticsAnalysis.HeapValue;

internal static class HeapDeclarationSdkChecks
{
    internal static void CheckSdk(string sdk)
    {
        byte[] Image(string name, string hash)
        {
            var image = File.ReadAllBytes(Path.Combine(sdk, "DotnetTools", "dotnet-format", name + ".dll"));
            Require(Convert.ToHexStringLower(SHA256.HashData(image)) == hash, name);
            return image;
        }
        var core = Image("Microsoft.CodeAnalysis", "26edbcba1cfee05ac666312df9d0f7f1184878b6a8a665d676c5eedd3bc1dc70");
        var csharp = Image("Microsoft.CodeAnalysis.CSharp", "2aa6967987b536528e2711f97d79e785123333176869d5d88296898ec712f7f2");

        // 027B660100042A reads Int32 FieldDef 04000166 on 02000069.
        const string region = "Microsoft.Cci.ExceptionHandlerRegion", first = region + "Finally", second = region + "Fault";
        const string getter = region + ".get_TryStartOffset(this " + region + ")";
        const string offset = "<TryStartOffset>k__BackingField", slot = region + "." + offset;
        var session = new AnalysisSession(implementation: core);
        var declaration = session.AnalyzeHeap(getter);
        var paths = declaration.AnalyzeReadPaths();
        var input = new HeapState().Object(1, first).Object(2, second).Object(3, region)
            .Field(1, slot, Int(7)).Field(2, slot, Int(23)).Field(3, offset, Int(5));
        Require(declaration is { DefinitionToken: 0x0600035C, RuntimeReceiverType: null } &&
            paths.Complete && paths.ReturnPath.Argument == 0 && paths.ReturnPath.Fields.SequenceEqual([new(region, offset)]) &&
            declaration.Evaluate(input, Null) is { Exception: nameof(NullReferenceException), Effects.IsEmpty: true } &&
            declaration.Evaluate(input, Ref(1)).Outcome == HeapOutcome.Unknown, paths.Reason ?? getter);
        var both = session.AnalyzeHeap(getter, runtimeTypes: [first, second]);
        var exact = session.AnalyzeHeapOn(getter, first, runtimeTypes: [second]);
        foreach (int id in new[] { 1, 2 })
        {
            var r = both.Evaluate(input, Ref(id));
            Require(r.ReturnValue == Int(id == 1 ? 7 : 23) && r.ReturnDependencies.SequenceEqual([Field(id, slot)]) &&
                r.Effects is [{ External: true, Write: false } read] && read.Site == paths.Reads.Single().Site,
                r.Reason ?? getter);
        }
        Require(exact.Evaluate(input, Ref(1)).ReturnValue == Int(7) &&
            exact.Evaluate(input, Ref(2)).Outcome == HeapOutcome.Unknown &&
            both.Evaluate(input, Ref(3)).Outcome == HeapOutcome.Unknown, "exact or abstract receiver");

        // 02037DF60600042A stores argument 1 into FieldDef 040006F6.
        const string ns = "Microsoft.CodeAnalysis.CSharp.", owner = ns + "UnboundLambdaState";
        const string leaf = ns + "PlainUnboundLambdaState", lambda = ns + "UnboundLambda";
        const string set = owner + ".SetUnboundLambda(this " + owner + "," + lambda + ")";
        const string field = owner + "._unboundLambda";
        var paired = new AnalysisSession(implementation: csharp, heapDependency: core);
        var effects = paired.AnalyzeHeap(set).AnalyzeEffects();
        Require(effects is { NoExternalRead: Verdict.Proved, NoExternalWrite: Verdict.Unknown, NoEscape: Verdict.Proved } &&
            effects.PossibleExternalWrites.SequenceEqual([new(set, set + " IL_0002")]), effects.Reason ?? set);
        var store = paired.AnalyzeHeapAssumingInitializedTypes(set, runtimeTypes: [leaf]);
        var state = new HeapState().Object(1, leaf).Object(2, lambda);
        foreach (var value in new[] { Ref(2), Null })
        {
            var r = store.Evaluate(state.Field(1, field, value == Null ? Ref(2) : Null), Ref(1), value);
            Require(store.DefinitionToken == 0x060018EF && store.RequiredInitializations.IsEmpty &&
                r.Outcome == HeapOutcome.Returned && r.After.ReferenceField(1, field) == value &&
                r.Effects is [{ External: true, Write: true } write] && write.Location == Field(1, field) &&
                write.DataDependencies.SequenceEqual([Argument(1)]), r.Reason ?? set);
        }
        // 06005A17 ends in add, not a direct return of either field.
        const string parser = ns + "Syntax.InternalSyntax.SyntaxParser";
        const string language = ns + "Syntax.InternalSyntax.LanguageParser";
        const string position = parser + ".get_CurrentTokenPosition(this " + parser + ")";
        const string token = parser + "._firstToken", delta = parser + "._tokenOffset";
        var sum = paired.AnalyzeHeapAssumingInitializedTypes(position, runtimeTypes: [language]);
        var parserState = new HeapState().Object(1, language).Field(1, token, Int(int.MaxValue)).Field(1, delta, Int(1));
        var valueAt = sum.Evaluate(parserState, Ref(1));
        Require(sum.DefinitionToken == 0x06005A17 && !paired.AnalyzeHeap(position).Complete &&
            sum.RequiredInitializations.Any(t => t.TypeName == parser) && !sum.AnalyzeReadPaths().Complete &&
            valueAt.ReturnValue == Int(int.MinValue) &&
            valueAt.Effects.Select(e => e.Location).SequenceEqual([Field(1, token), Field(1, delta)]) &&
            valueAt.ReturnDependencies.ToHashSet().SetEquals([Field(1, token), Field(1, delta)]),
            valueAt.Reason ?? "abstract parser reads, addition and initialization");

        Console.WriteLine("Passed SDK abstract declarations, inherited reads and writes on concrete receivers.");
    }

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }
}
