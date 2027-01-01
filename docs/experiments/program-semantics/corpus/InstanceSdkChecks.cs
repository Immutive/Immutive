using Immutive.SemanticsAnalysis;
using static Immutive.SemanticsAnalysis.HeapLocation;
using static Immutive.SemanticsAnalysis.HeapValue;

// HeapScope checks the SDK image hashes, declaration bindings and null invocations.
// These expectations come from the corresponding FieldDefs and IL, without loading the images.
internal static class InstanceSdkChecks
{
    private const string Collection = "Microsoft.CodeAnalysis.CSharp.BoundCollectionExpression";
    private const string Conversion = "Microsoft.CodeAnalysis.CSharp.BoundConversion";
    private const string Pattern = "Microsoft.CodeAnalysis.CSharp.BoundBinaryPattern";
    private const string Literal = "Microsoft.CodeAnalysis.CSharp.BoundDefaultLiteral";
    private const string Stream = "Microsoft.DiaSymReader.ComMemoryStream";
    private const string Block = "Microsoft.CodeAnalysis.FlowAnalysis.BasicBlock";
    private const string Branch = "Microsoft.CodeAnalysis.FlowAnalysis.ControlFlowBranch";
    private const string Lexer = "Microsoft.CodeAnalysis.CSharp.Syntax.InternalSyntax.AbstractLexer";

    internal static bool Check(HeapSummary summary)
    {
        switch (summary.Method)
        {
            case Collection + ".GetUnconvertedCollectionCreation(this " + Collection + ")":
            case Collection + ".Validate(this " + Collection + ")":
            {
                // 06000EBE follows BoundConversion.Operand until the reference
                // no longer denotes a conversion. 06000EC0 also reads 0400050F.
                bool validate = summary.DefinitionToken == 0x06000EC0;
                Require(summary.DefinitionToken == 0x06000EBE || validate);
                const string creation = "<CollectionCreation>k__BackingField";
                const string operand = "<Operand>k__BackingField";
                const string placeholder = "<CollectionBuilderElementsPlaceholder>k__BackingField";
                var chain = new HeapState().Object(1, Collection).Object(2, Conversion).Object(3, Conversion)
                    .Field(2, operand, Ref(3)).Field(3, operand, Ref(1)).Field(1, placeholder, Null);
                foreach (var initial in new[] { Null, Ref(1), Ref(2), Ref(3) })
                {
                    var expected = new List<HeapLocation> { Field(1, creation) };
                    if (initial == Ref(2)) expected.Add(Field(2, operand));
                    if (initial == Ref(2) || initial == Ref(3)) expected.Add(Field(3, operand));
                    var result = summary.Evaluate(chain.Field(1, creation, initial), Ref(1));
                    var last = expected[^1];
                    if (validate) expected.Add(Field(1, placeholder));
                    Require(result is { Outcome: HeapOutcome.Returned, Allocated.IsEmpty: true } &&
                        result.Effects.All(e => e.External && !e.Write) &&
                        result.Effects.Select(e => e.Location).SequenceEqual(expected) &&
                        (validate ? result.ReturnValue == null && result.ReturnDependencies.IsEmpty :
                            result.ReturnValue == (initial == Null ? Null : Ref(1)) &&
                            result.ReturnDependencies.SequenceEqual([last])));
                }
                return true;
            }
            case Pattern + ".Validate(this " + Pattern + ")":
                // 02289A0E0006262A calls get_Disjunction then pops the result.
                // The getter reads Boolean FieldDef 040004FB (027BFB0400042A).
                const string backing = "<Disjunction>k__BackingField";
                Require(summary.DefinitionToken == 0x06000E99);
                foreach (int flag in new[] { 0, 1 })
                {
                    var r = summary.Evaluate(new HeapState().Object(1, Pattern).Field(1, backing, Int(flag)), Ref(1));
                    Require(r is { Outcome: HeapOutcome.Returned, ReturnValue: null, Allocated.IsEmpty: true } &&
                        r.Effects is [var read] && Access(read, backing, false, Int(flag)) &&
                        read.DataDependencies.SequenceEqual([Field(1, backing)]) && r.ReturnDependencies.IsEmpty);
                }
                return true;
            case Literal + ".Update(this " + Literal + ")":
                // ldarg.0, ret. The caller can distinguish a copy from the receiver.
                Require(summary.DefinitionToken == 0x06001148);
                var literals = new HeapState().Object(1, Literal).Object(2, Literal);
                foreach (int id in new[] { 1, 2 })
                {
                    var result = summary.Evaluate(literals, Ref(id));
                    Require(result is { Outcome: HeapOutcome.Returned, Effects.IsEmpty: true, Allocated.IsEmpty: true } &&
                        result.ReturnValue == Ref(id) && result.ReturnDependencies.SequenceEqual([Argument(0)]));
                }
                return true;
            case Stream + ".SetPosition(this " + Stream + ",int)":
                Require(summary.DefinitionToken == 0x06000886);
                var stream = new HeapState().Object(1, Stream).Field(1, "_position", Int(2)).Field(1, "_length", Int(5));
                foreach (int input in new[] { int.MinValue, 0, 3, 5, 6, int.MaxValue })
                {
                    var r = summary.Evaluate(stream, Ref(1), Int(input));
                    int p = Math.Max(0, input);
                    // IL_0009 writes position before IL_0010 reads length. Only a strict increase writes length.
                    Require(r.Outcome == HeapOutcome.Returned && r.ReturnValue == Int(p) &&
                        r.After.Int32Field(1, "_position") == p && r.After.Int32Field(1, "_length") == Math.Max(5, p) &&
                        r.Effects.Length == (p > 5 ? 3 : 2) &&
                        Access(r.Effects[0], "_position", true, Int(p)) && Access(r.Effects[1], "_length", false, Int(5)) &&
                        (p <= 5 || Access(r.Effects[2], "_length", true, Int(p))) &&
                        (input < 0 ? r.ReturnDependencies.IsEmpty : r.ReturnDependencies.SequenceEqual([Argument(1)])));
                }
                return true;
            case Block + ".SetSuccessors(this " + Block + "," + Branch + "," + Branch + ")":
                Require(summary.DefinitionToken == 0x0600224C);
                var block = new HeapState().Object(1, Block).Object(2, Branch).Object(3, Branch);
                foreach (var (next, conditional) in new[] { (Ref(2), Ref(3)), (Ref(3), Ref(3)), (Null, Ref(2)), (Ref(2), Null) })
                {
                    var r = summary.Evaluate(block, Ref(1), next, conditional);
                    Require(r is { Outcome: HeapOutcome.Returned, ReturnValue: null, Allocated.IsEmpty: true } &&
                        r.Effects is [var a, var b] && Access(a, "_lazySuccessor", true, next) &&
                        Access(b, "_lazyConditionalSuccessor", true, conditional) &&
                        a.DataDependencies.SequenceEqual([Argument(1)]) && b.DataDependencies.SequenceEqual([Argument(2)]) &&
                        r.After.Field(1, "_lazySuccessor") == next && r.After.Field(1, "_lazyConditionalSuccessor") == conditional);
                }
                return true;
            case Lexer + ".GetLexemeOffsetFromPosition(this " + Lexer + ",int)":
                // Despite the name, this TypeDef is concrete. The subtraction is unchecked.
                Require(summary.DefinitionToken == 0x0600567F);
                const string start = "LexemeStartPosition";
                foreach (var (s, p, expected) in new[] { (5, 4, 4), (5, 5, 0), (5, 8, 3), (-1, int.MaxValue, int.MinValue) })
                {
                    var r = summary.Evaluate(new HeapState().Object(1, Lexer).Field(1, start, Int(s)), Ref(1), Int(p));
                    Require(r.Outcome == HeapOutcome.Returned && r.ReturnValue == Int(expected) &&
                        r.Effects.Length == (p < s ? 1 : 2) && r.Effects.All(a => Access(a, start, false, Int(s))));
                }
                return true;
        }

        return false;

        void Require(bool ok)
        {
            if (!ok) throw new InvalidOperationException("Review the SDK instance behavior of " + summary.Method);
        }
    }

    private static bool Access(HeapAccess a, string field, bool write, HeapValue value) =>
        a.External && a.Location == Field(1, field) && a.Write == write && a.Value == value;
}
