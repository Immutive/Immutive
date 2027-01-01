using Immutive.SemanticsAnalysis;
using static Immutive.SemanticsAnalysis.HeapLocation;
using static Immutive.SemanticsAnalysis.HeapValue;

// Expectations from the pinned SDK IL. Test states describe the heap
// after the stated initializations, without asserting constructor reachability.
internal static class ConditionalSdkChecks
{
    private const string CSharp = "Microsoft.CodeAnalysis.CSharp.";
    private const string Symbol = CSharp + "Symbol";
    private const string Symbols = CSharp + "Symbols.";
    private const string Constructor = Symbols + "SourceConstructorSymbol";
    private const string Factory = CSharp + "SyntheticBoundNodeFactory";
    private const string Binder = CSharp + "Binder";
    private const string Expression = CSharp + "BoundExpression";
    private const string Dag = CSharp + "DecisionDagBuilder";
    private const string Engine = "Microsoft.Build.BackEnd.BuildRequestEngine";
    private const string Text = "Microsoft.CodeAnalysis.Text.LargeText";

    internal static int Check(HeapSummary summary)
    {
        switch (summary.Method)
        {
            case Binder + ".GetSwitchBinder(" + Binder + ")":
            {
                const string target = CSharp + "SwitchBinder";
                Premises(0x060004F2, Binder, target);
                // Binder.Next (0400000F) is read only before finding a SwitchBinder.
                const string next = "<Next>k__BackingField";
                var state = new HeapState().Object(1, Binder).Object(2, target).Field(1, next, Ref(2));
                var found = summary.Evaluate(state, Ref(1));
                Require(found.ReturnValue == Ref(2) && found.Effects is [{ Write: false } read] &&
                    read.Location == Field(1, next) && found.ReturnDependencies.SequenceEqual([read.Location]));
                Require(summary.Evaluate(state, Ref(2)) is { Effects.IsEmpty: true } direct &&
                    direct.ReturnValue == Ref(2));
                Require(summary.Evaluate(state, Null).ReturnValue == Null);
                return 3;
            }
            case Binder + ".TryGetContextualAttributeBinder(" + Binder + ")":
            {
                Premises(0x06000560, Binder);
                var state = new HeapState().Object(1, CSharp + "ContextualAttributeBinder");
                // BinderFlags is UInt32. Without bit 27 the loop exits before isinst.
                foreach (int flags in new[] { 0, 1 << 27 })
                {
                    var value = summary.Evaluate(state.Field(1, Binder + ".Flags", Int(flags)), Ref(1));
                    Require(value.ReturnValue == (flags == 0 ? Null : Ref(1)) &&
                        value.Effects is [{ Write: false } read] && read.Value == Int(flags));
                }
                return 2;
            }
            case Binder + ".GetValueSymbolIfTypeOrValueReceiver(" + Expression + ")":
            {
                Premises(0x0600037F, Binder, Symbol);
                const string link = "<Value>k__BackingField";
                var state = new HeapState().Object(1, CSharp + "BoundQueryClause").Field(1, link, Null);
                var r = summary.Evaluate(state, Ref(1));
                Require(r.ReturnValue == Null && r.Effects is [{ Write: false } read] && read.Location == Field(1, link));
                return 1;
            }
            case Dag + ".SkipAllTypeEvaluations(" + CSharp + "BoundDagTypeEvaluation)":
            case Dag + ".NotTypeEvaluationInput(" + CSharp + "BoundDagTemp)":
            case Dag + ".NotTypeEvaluationInput(" + CSharp + "BoundDagTest)":
            {
                bool skip = summary.Method.Contains(".SkipAll", StringComparison.Ordinal);
                bool temp = summary.Method.EndsWith(".BoundDagTemp)", StringComparison.Ordinal);
                Premises(skip ? 0x0600078B : temp ? 0x0600078C : 0x0600078D, Dag);
                // Input (04000539) supplies a temp whose Source (04000537)
                // is null, so no type evaluation can be unwrapped.
                const string input = CSharp + "BoundDagTest.<Input>k__BackingField";
                const string source = "<Source>k__BackingField";
                var state = new HeapState().Object(1, CSharp + "BoundDagTypeEvaluation")
                    .Object(2, CSharp + "BoundDagTemp").Field(1, input, Ref(2)).Field(2, source, Null);
                var r = summary.Evaluate(state, temp ? Ref(2) : Ref(1));
                Require(r.ReturnValue == (skip ? Null : Ref(2)) && r.Effects.Length == (temp ? 1 : skip ? 3 : 2) &&
                    r.Effects.All(e => !e.Write) && r.Effects[temp ? 0 : 1].Location == Field(2, source));
                return 1;
            }
            case CSharp + "BoundExpressionExtensions.GetTypeOrFunctionType(" + Expression + ")":
            case CSharp + "BoundExpressionExtensions.GetFunctionType(" + Expression + ")":
            {
                bool fallback = summary.Method.Contains(".GetTypeOr", StringComparison.Ordinal);
                const string function = Symbols + "FunctionTypeSymbol";
                Premises(fallback ? 0x0600119A : 0x0600119B, Symbol, function,
                    Symbols + "NamespaceOrTypeSymbol", Symbols + "TypeSymbol");
                const string field = "<FunctionType>k__BackingField";
                var state = new HeapState().Object(1, CSharp + "BoundMethodGroup").Object(2, function)
                    .Field(1, Expression + ".<Type>k__BackingField", Null).Field(1, field, Ref(2));
                var r = summary.Evaluate(state, Ref(1));
                Require(r.ReturnValue == Ref(2) && r.Effects.Length == (fallback ? 2 : 1) &&
                    r.ReturnDependencies.SequenceEqual([Field(1, field)]));
                return 1;
            }
            case Constructor + ".InitializePartialConstructorParts(" + Constructor + "," + Constructor + ")":
            {
                Premises(0x06007F74, Symbol);
                // Two stfld instructions for 04001FFE. A fault in the second
                // store leaves the first committed, even when it wrote null.
                const string link = "_otherPartOfPartial";
                var state = new HeapState().Object(1, Constructor).Object(2, Constructor)
                    .Field(1, link, Ref(1)).Field(2, link, Null);
                foreach (var (a, b) in new[] { (Ref(1), Ref(2)), (Ref(1), Ref(1)), (Ref(1), Null), (Null, Ref(2)) })
                {
                    var r = summary.Evaluate(state, a, b);
                    int stores = a == Null ? 0 : b == Null ? 1 : 2;
                    Require(r.Complete && r.ReturnValue == null && r.Effects.Length == stores &&
                        r.Exception == (stores < 2 ? nameof(NullReferenceException) : null) &&
                        r.After.Field(1, link) == (stores == 0 ? Ref(1) : b) &&
                        r.After.Field(2, link) == (stores == 2 && b == Ref(2) ? a : Null));
                    for (int i = 0; i < stores; i++)
                    {
                        var store = r.Effects[i];
                        Require(store.External && store.Write && store.Location == Field(i == 0 ? 1 : b.ObjectId, link) &&
                            store.Value == (i == 0 ? b : a) && store.DataDependencies.SequenceEqual([Argument(1 - i)]));
                    }
                }
                return 4;
            }
            case Engine + ".GetNextBuildRequestId(this " + Engine + ")":
            {
                Premises(0x06001BFE, Engine);
                // 04000975 is incremented with add, then bge.s skips the
                // second write for any nonnegative result, including zero.
                const string id = "_nextBuildRequestId";
                foreach (int initial in new[] { -2, -1, 0, int.MaxValue - 1, int.MaxValue })
                {
                    var r = summary.Evaluate(new HeapState().Object(1, Engine).Field(1, id, Int(initial)), Ref(1));
                    int next = unchecked(initial + 1);
                    int expected = next < 0 ? 1 : next;
                    Require(r.Outcome == HeapOutcome.Returned && r.ReturnValue == Int(expected) &&
                        r.After.Int32Field(1, id) == expected &&
                        r.Effects.All(a => a.External && a.Location == Field(1, id)) &&
                        r.Effects.Where(a => a.Write).Select(a => a.Value).SequenceEqual(
                            next < 0 ? [Int(next), Int(1)] : [Int(next)]) &&
                        r.Effects.Where(a => !a.Write).Select(a => a.Value).SequenceEqual(
                            [Int(initial), Int(next), Int(expected)]));
                }
                return 5;
            }
            case Text + ".GetIndexFromPosition(this " + Text + ",int)":
            {
                Premises(0x060023E5, "Microsoft.CodeAnalysis.Text.SourceText");
                // 0400113E supplies the offsets to ArrayExtensions.BinarySearch
                // (06000132). Compare with a linear floor search on distinct keys.
                const string offsets = "_chunkStartOffsets";
                var state = new HeapState().Object(1, Text);
                int[] starts = [0, 4, 11];
                foreach (int position in new[] { -1, 0, 3, 4, 10, int.MaxValue })
                {
                    var r = summary.Evaluate(state.Array(2, starts).Field(1, offsets, Ref(2)), Ref(1), Int(position));
                    Require(r.Outcome == HeapOutcome.Returned && r.ReturnValue == Int(starts.Count(x => x <= position) - 1) &&
                        r.Effects.All(a => a.External && !a.Write) && r.Effects[0].Location == Field(1, offsets));
                }
                var empty = summary.Evaluate(state.Array(2).Field(1, offsets, Ref(2)), Ref(1), Int(0));
                var fault = summary.Evaluate(state.Field(1, offsets, Null), Ref(1), Int(0));
                Require(empty.ReturnValue == Int(-1) && fault.Exception == nameof(NullReferenceException) &&
                    fault.Effects is [{ Write: false } read] && read.Location == Field(1, offsets));
                return 8;
            }
            case Factory + ".CheckCurrentType(this " + Factory + ")":
            {
                Premises(0x06002F44, Symbol, Symbols + "NamedTypeSymbol", Symbols + "NamespaceOrTypeSymbol",
                    Symbols + "TypeSymbol");
                // call get_CurrentType (06002F3C), pop, ret. The getter's
                // read is observable even though its result is discarded.
                const string field = "_currentType";
                var r = summary.Evaluate(new HeapState().Object(1, Factory).Field(1, field, Null), Ref(1));
                Require(r is { Outcome: HeapOutcome.Returned, ReturnValue: null } &&
                    r.Effects is [{ External: true, Write: false } read] && read.Location == Field(1, field) &&
                    read.Value == Null && read.Site.Contains("get_CurrentType", StringComparison.Ordinal));
                return 1;
            }
            default: return 0;
        }

        void Premises(int token, params string[] names) => Require(summary.DefinitionToken == token &&
            summary.RequiredInitializations.Select(t => t.TypeName).SequenceEqual(names));
        void Require(bool condition)
        {
            if (!condition) throw new InvalidOperationException("Review conditional SDK behavior of " + summary.Method);
        }
    }
}
