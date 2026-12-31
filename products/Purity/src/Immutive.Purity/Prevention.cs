using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace Immutive.Purity;

internal sealed partial class Inspection
{
    private System.Collections.Generic.HashSet<SyntaxNode>? deadStatements;

    // Fold only operations whose language semantics rule out evaluation.
    // Still visit the condition itself, including any calls on the left.
    private bool Skipped(IOperation op)
    {
        if (op is IInvocationOperation call && Omitted(call)) return true;
        switch (op.Parent)
        {
            case IConditionalOperation branch when op != branch.Condition && Truth(branch.Condition) is bool test:
                return op == (test ? branch.WhenFalse : branch.WhenTrue);
            case IBinaryOperation { OperatorMethod: null, IsLifted: false } binary when
                op == binary.RightOperand && binary.OperatorKind is
                    BinaryOperatorKind.ConditionalAnd or BinaryOperatorKind.ConditionalOr:
                return Truth(binary.LeftOperand) == (binary.OperatorKind == BinaryOperatorKind.ConditionalOr);
            case IConditionalAccessOperation access when access.WhenNotNull == op:
                return access.Operation.ConstantValue is { HasValue: true, Value: null };
            case ICoalesceOperation coalesce when op == coalesce.WhenNull:
                return Present(coalesce.Value);
            case IWhileLoopOperation loop:
                if (loop.ConditionIsTop) return op == loop.Body && loop.Condition != null && Truth(loop.Condition) == false;
                return op == loop.Condition && NoIteration(loop.Body);
            case IForLoopOperation loop when op == loop.Body || loop.AtLoopBottom.Contains(op):
                return loop.Condition != null && Truth(loop.Condition) == false ||
                    op != loop.Body && NoIteration(loop.Body);
            case ISwitchExpressionArmOperation arm when arm.Value == op || arm.Guard == op:
                return arm.Value == op && arm.Guard != null && Truth(arm.Guard) == false ||
                    arm.Parent is ISwitchExpressionOperation { Value: { } value } &&
                    arm.Pattern is IConstantPatternOperation { Value: { } match } &&
                    value.ConstantValue.HasValue && match.ConstantValue.HasValue &&
                    SymbolEqualityComparer.Default.Equals(value.Type, match.Type) &&
                    !Equals(value.ConstantValue.Value, match.ConstantValue.Value);
            case IBlockOperation or ISwitchCaseOperation when op.Syntax is StatementSyntax statement:
                return Unreachable(statement);
            default:
                return false;
        }
    }

    private static bool? Truth(IOperation value, int depth = 0)
    {
        if (value.ConstantValue is { HasValue: true, Value: bool b }) return b;
        if (depth >= 8) return null;
        if (value is IBinaryOperation { OperatorMethod: null, IsLifted: false } binary &&
            binary.OperatorKind is BinaryOperatorKind.ConditionalAnd or BinaryOperatorKind.ConditionalOr &&
            binary.Type?.SpecialType == SpecialType.System_Boolean)
        {
            var stop = binary.OperatorKind == BinaryOperatorKind.ConditionalOr;
            if (binary.RightOperand.ConstantValue is { HasValue: true, Value: bool right } && right == stop ||
                Truth(binary.LeftOperand, depth + 1) == stop) return stop;
        }
        return null;
    }

    private static bool Present(IOperation value, int depth = 0)
    {
        if (value.ConstantValue is { HasValue: true, Value: not null }) return true;
        if (depth >= 8) return false;
        if (value.Type is { IsValueType: true } type &&
            type.OriginalDefinition.SpecialType != SpecialType.System_Nullable_T) return true;
        return value switch
        {
            IConversionOperation { Conversion.IsNullable: true, OperatorMethod: null } lift =>
                Present(lift.Operand, depth + 1),
            IConditionalAccessOperation access => Present(access.Operation, depth + 1) &&
                Present(access.WhenNotNull, depth + 1),
            ICoalesceOperation { ValueConversion.IsUserDefined: false } coalesce =>
                Present(coalesce.WhenNull, depth + 1),
            IConditionalOperation { WhenFalse: { } other } choice =>
                Present(choice.WhenTrue, depth + 1) && Present(other, depth + 1),
            _ => false
        };
    }

    private bool NoIteration(IOperation body)
    {
        if (body.Syntax is not StatementSyntax syntax) return false;
        return contracts.Unreachable(Model(syntax.SyntaxTree), syntax, token, iteration: true);
    }

    private bool Unreachable(StatementSyntax statement)
    {
        if (statement is LabeledStatementSyntax or LocalFunctionStatementSyntax) return false;
        // Control flow is a property of the bound source, not the caller.
        if (statement.Parent is SwitchSectionSyntax section)
        {
            if (section.Parent is not SwitchStatementSyntax sw ||
                !Model(sw.SyntaxTree).GetConstantValue(sw.Expression, token).HasValue) return false;
            return contracts.Unreachable(Model(statement.SyntaxTree), statement, token);
        }
        if (statement.Parent is not BlockSyntax block) return false;
        if (deadStatements?.Contains(statement) == true) return true;
        var previous = statement.GetFirstToken().GetPreviousToken().Parent;
        if (previous is not (ReturnStatementSyntax or ThrowStatementSyntax or BreakStatementSyntax or
            ContinueStatementSyntax or GotoStatementSyntax or BlockSyntax or SwitchStatementSyntax)) return false;
        // Most early returns are guarded. If the guard can be false it
        // cannot make the next statement unreachable on its own.
        var outer = previous is BlockSyntax closing ? closing.Parent : previous.Parent;
        if (outer is IfStatementSyntax { Else: null } guard && guard.Parent == block &&
            Model(guard.SyntaxTree).GetConstantValue(guard.Condition, token) is not { HasValue: true, Value: true })
            return false;
        if (!contracts.Unreachable(Model(statement.SyntaxTree), statement, token)) return false;
        int i = block.Statements.IndexOf(statement);
        if (i < 0) return false;
        for (int j = i + 1; j < block.Statements.Count && j - i < remaining; j++)
        {
            token.ThrowIfCancellationRequested();
            if (block.Statements[j] is LabeledStatementSyntax) break;
            (deadStatements ??= []).Add(block.Statements[j]);
        }
        return true;
    }

    // A call omitted by ConditionalAttribute does not evaluate its arguments.
    // The symbols come from the caller's file, including #define / #undef.
    private bool Omitted(IInvocationOperation call)
    {
        var target = call.TargetMethod;
        if (!target.IsConditional || !target.ReturnsVoid) return false;
        bool found = false;
        for (IMethodSymbol? method = target; method != null; method = method.OverriddenMethod)
        {
            token.ThrowIfCancellationRequested();
            foreach (var attribute in method.GetAttributes())
            {
                if (attribute.AttributeClass is not { Name: "ConditionalAttribute" } type ||
                    !FrameworkType(type, "System.Diagnostics.ConditionalAttribute")) continue;
                if (attribute.ConstructorArguments.Length != 1 || attribute.ConstructorArguments[0].Value is not string symbol) return false;
                found = true;
                var tree = call.Syntax.SyntaxTree;
                bool defined = tree.Options.PreprocessorSymbolNames.Contains(symbol);
                var top = tree.GetRoot(token);
                if (top.ContainsDirectives)
                    foreach (var trivia in top.GetFirstToken(includeZeroWidth: true).LeadingTrivia)
                    {
                        token.ThrowIfCancellationRequested();
                        if (trivia.IsKind(SyntaxKind.DefineDirectiveTrivia) &&
                            trivia.GetStructure() is DefineDirectiveTriviaSyntax { IsActive: true } add &&
                            add.Name.ValueText == symbol) defined = true;
                        if (trivia.IsKind(SyntaxKind.UndefDirectiveTrivia) &&
                            trivia.GetStructure() is UndefDirectiveTriviaSyntax { IsActive: true } remove &&
                            remove.Name.ValueText == symbol) defined = false;
                    }
                if (defined) return false;
            }
        }
        return found;
    }

    private bool InvokeLocal(IInvocationOperation call, IMethodSymbol owner, int level)
    {
        if (call.TargetMethod.MethodKind != MethodKind.DelegateInvoke || call.Instance == null ||
            level >= 128 || !HasStack()) return false;
        var value = call.Instance;
        if (value is ILocalReferenceOperation reference && StableInitializer(reference.Local) is { } init)
        {
            var model = Model(init.SyntaxTree);
            if (model.GetSymbolInfo(init.Value, token).Symbol is IMethodSymbol target &&
                contracts.Boundary(target))
            {
                ReportBoundary(call, target);
                return true;
            }
            value = model.GetOperation(init.Value, token);
        }
        if (value is IDelegateCreationOperation creation) value = creation.Target;
        if (value is not IAnonymousFunctionOperation function) return false;
        // Finding an effect is useful even when storage of the delegate
        // precludes a positive purity proof.
        Report(PurityAnalyzer.Unknown, call.Syntax.GetLocation(), "delegate invocation");
        VisitLambda(function, owner, level + 1);
        return true;
    }

    // A helper with an unverified delegate parameter can still execute a
    // known lambda. Recheck each call independently, even when its helper
    // was already visited. A stored or merely forwarded value is not a call.
    private void InspectDirectCallbacks(IInvocationOperation call, IMethodSymbol owner, int level)
    {
        var target = call.TargetMethod;
        if (conditionBudget <= 0 || target.IsGenericMethod || call.IsVirtual || target.IsAsync ||
            target.MethodKind != MethodKind.Ordinary || !HasStack()) return;
        foreach (var argument in call.Arguments)
        {
            if (argument is not { Parameter: { RefKind: RefKind.None } parameter,
                Value: IDelegateCreationOperation { Target: IAnonymousFunctionOperation lambda } }) continue;
            if (SourceBody(target) is not { } body) return;
            foreach (var node in body.DescendantsAndSelf())
            {
                token.ThrowIfCancellationRequested();
                if (--conditionBudget < 0) return;
                if (node is not IParameterReferenceOperation { Parent: IInvocationOperation invoke } read ||
                    invoke.Instance != read || invoke.TargetMethod.MethodKind != MethodKind.DelegateInvoke ||
                    !SymbolEqualityComparer.Default.Equals(read.Parameter, parameter) || !Stable(read) ||
                    ExcludedByArgument(read, call, target, null) || !DirectPath(read)) continue;
                VisitLambda(lambda, owner, level + 1);
                break;
            }
        }

        bool DirectPath(IOperation child)
        {
            for (IOperation? item = child; item != null; item = item.Parent)
                if (--conditionBudget < 0 || item is IAnonymousFunctionOperation or ILocalFunctionOperation or
                    INameOfOperation || Skipped(item)) return false;
            return true;
        }
    }

    private bool DirectEffect(IOperation operation, IMethodSymbol owner)
    {
        switch (operation)
        {
            case IPropertyReferenceOperation access when
                FrameworkCatalog.Lookup(compilation, access.Property) switch
                {
                    FrameworkRule.Effect => true,
                    FrameworkRule.Clock => SystemClock(access.Instance),
                    _ => false
                }:
                State(access, access.Property);
                return true;
            case IObjectCreationOperation { Constructor: { Parameters.Length: 0, ContainingType.Name: "Random" } ctor }
                when FrameworkType(ctor.ContainingType, "System.Random"):
                Report(PurityAnalyzer.Effect, operation.Syntax.GetLocation(), "creates an unseeded Random");
                return true;
            case IAssignmentOperation assignment:
                return ExternalWrite(assignment.Target, owner);
            case IIncrementOrDecrementOperation update:
                return ExternalWrite(update.Target, owner);
            default:
                return false;
        }
    }

    // Only classify storage that is visibly shared with the caller.
    // Constructing or mutating a local value is not evidence of an effect.
    private bool ExternalWrite(IOperation target, IMethodSymbol owner)
    {
        // A helper's parameter may point to a fresh local in its caller.
        // 'out' can be another result and remains unverified.
        if (path.Count > 1) return false;
        string? name = target switch
        {
            IParameterReferenceOperation { Parameter.RefKind: RefKind.Ref } p => p.Parameter.Name,
            IArrayElementReferenceOperation array => SharedInput(array.ArrayReference)?.Name,
            IFieldReferenceOperation { Instance: { } instance } field when Shared(instance) => field.Field.Name,
            IPropertyReferenceOperation { Instance: { } instance } property when Shared(instance) &&
                AutomaticProperty(property.Property) => property.Property.Name,
            _ => null
        };
        if (name == null) return false;
        Report(PurityAnalyzer.Effect, target.Syntax.GetLocation(), $"writes {name}");
        return true;

        IParameterSymbol? SharedInput(IOperation value)
        {
            if (value is ILocalReferenceOperation alias && StableInitializer(alias.Local) is { } init)
                value = Model(init.SyntaxTree).GetOperation(init.Value, token) ?? value;
            return value is IParameterReferenceOperation input && (input.Parameter.RefKind == RefKind.Ref ||
                input.Type?.IsReferenceType == true && Stable(input)) ? input.Parameter : null;
        }

        bool Shared(IOperation instance) =>
            SharedInput(instance) != null ||
            instance is IInstanceReferenceOperation { ReferenceKind: InstanceReferenceKind.ContainingTypeInstance } &&
                owner.MethodKind == MethodKind.Ordinary && owner.ContainingType.IsReferenceType;
    }

    // The singleton alone does not read time. A caller-supplied provider can
    // return a fixed instant, so only recognize the actual system receiver.
    private bool SystemClock(IOperation? receiver)
    {
        if (receiver is ILocalReferenceOperation local && StableInitializer(local.Local) is { } init)
            receiver = Model(init.SyntaxTree).GetOperation(init.Value, token);
        return receiver is IPropertyReferenceOperation { Property: { IsStatic: true, Name: "System" } property }
            && FrameworkType(property.ContainingType, "System.TimeProvider");
    }
}
