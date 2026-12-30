using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace Immutive.Purity;

internal sealed partial class Inspection
{
    private System.Collections.Generic.HashSet<SyntaxNode>? deadStatements;

    // Use C#'s bound constants, not a textual test. In particular, neither
    // a user-defined conditional operator nor eager &/| can skip its operand.
    private bool Skipped(IOperation op)
    {
        switch (op.Parent)
        {
            case IConditionalOperation branch when branch.Condition.ConstantValue is { HasValue: true, Value: bool test }:
                return op == (test ? branch.WhenFalse : branch.WhenTrue);
            case IBinaryOperation { OperatorMethod: null, IsLifted: false } binary when
                op == binary.RightOperand && binary.LeftOperand.ConstantValue is { HasValue: true, Value: bool left }:
                return binary.OperatorKind == (left ? BinaryOperatorKind.ConditionalOr : BinaryOperatorKind.ConditionalAnd);
            case ICoalesceOperation coalesce when op == coalesce.WhenNull:
                return coalesce.Value.ConstantValue is { HasValue: true, Value: not null };
            case IWhileLoopOperation { ConditionIsTop: true, Condition.ConstantValue: { HasValue: true, Value: false } } loop:
                return op == loop.Body;
            case IForLoopOperation { Condition.ConstantValue: { HasValue: true, Value: false } } loop:
                return op == loop.Body || loop.AtLoopBottom.Contains(op);
            case IBlockOperation when op.Syntax is StatementSyntax statement && statement.Parent is BlockSyntax block:
                // A label or a jump can invalidate a purely lexical test.
                // Ask Roslyn only at a potential break in straight-line flow.
                if (statement is LabeledStatementSyntax or LocalFunctionStatementSyntax) return false;
                if (deadStatements?.Contains(statement) == true) return true;
                var previous = statement.GetFirstToken().GetPreviousToken().Parent;
                if (previous is not (ReturnStatementSyntax or ThrowStatementSyntax or BreakStatementSyntax or
                    ContinueStatementSyntax or GotoStatementSyntax or BlockSyntax)) return false;
                if (Model(statement.SyntaxTree).AnalyzeControlFlow(statement) is not
                    { Succeeded: true, StartPointIsReachable: false }) return false;
                int i = block.Statements.IndexOf(statement);
                if (i < 0) return false;
                // Do not cross a potential jump target. Bound the extra
                // scan even when the remainder of the block is enormous.
                for (int j = i + 1; j < block.Statements.Count && j - i < remaining; j++)
                {
                    token.ThrowIfCancellationRequested();
                    if (block.Statements[j] is LabeledStatementSyntax) break;
                    (deadStatements ??= []).Add(block.Statements[j]);
                }
                return true;
            default:
                return false;
        }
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
            case IInvocationOperation call when ExternalAction(call) && !InterceptedQuery(call):
                Report(PurityAnalyzer.Effect, call.Syntax.GetLocation(), $"calls {MemberName(call.TargetMethod)}");
                return true;
            case IPropertyReferenceOperation access when AmbientState(access.Property):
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

    private bool AmbientState(IPropertySymbol property)
    {
        if (!property.IsStatic) return false;
        var type = property.ContainingType;
        return property.Name switch
        {
            "CurrentCulture" or "CurrentUICulture" => FrameworkType(type, "System.Globalization.CultureInfo"),
            "CurrentDirectory" or "CurrentManagedThreadId" or "ProcessId" or "MachineName" or "UserName"
                => FrameworkType(type, "System.Environment"),
            "Shared" => FrameworkType(type, "System.Random"),
            "Local" => FrameworkType(type, "System.TimeZoneInfo"),
            _ => false
        };
    }

    private bool ExternalAction(IInvocationOperation call)
    {
        var method = call.TargetMethod;
        var type = method.ContainingType;
        // Resolve the actual BCL symbol. A similarly named source or extension
        // method must go through ordinary analysis.
        switch (type.Name)
        {
            case "Console":
                return method.Name is "Write" or "WriteLine" or "Read" or "ReadKey" or "ReadLine" or
                    "Clear" or "Beep" or "SetOut" or "SetIn" or "SetError" &&
                    (FrameworkType(type, "System.Console") || LibraryType(type, "System.Console", "System.Console"));
            case "File":
            case "Directory":
                return method.Name is "Exists" or "WriteAllText" or "WriteAllLines" or "WriteAllBytes" or
                    "WriteAllTextAsync" or "WriteAllLinesAsync" or "WriteAllBytesAsync" or
                    "ReadAllText" or "ReadAllLines" or "ReadAllBytes" or "ReadAllTextAsync" or
                    "ReadAllLinesAsync" or "ReadAllBytesAsync" or "AppendAllText" or "AppendAllTextAsync" or
                    "AppendAllLines" or "AppendAllLinesAsync" or "Create" or "CreateDirectory" or
                    "Copy" or "Delete" or "Move" or "Open" or "OpenRead" or "OpenWrite" or "OpenText" or
                    "GetFiles" or "GetDirectories" or "GetCurrentDirectory" or "SetCurrentDirectory" &&
                    (FrameworkType(type, "System.IO." + type.Name) ||
                        LibraryType(type, "System.IO.FileSystem", "System.IO." + type.Name));
            case "Environment":
                return method.Name is "GetEnvironmentVariable" or "GetEnvironmentVariables" or
                    "SetEnvironmentVariable" or "GetCommandLineArgs" or "Exit" or "FailFast" &&
                    FrameworkType(type, "System.Environment");
            case "Stopwatch":
                return method.Name is "GetTimestamp" or "StartNew" &&
                    (FrameworkType(type, "System.Diagnostics.Stopwatch") ||
                     LibraryType(type, "System.Diagnostics.DiagnosticSource", "System.Diagnostics.Stopwatch"));
            case "Random":
                return method.Name is "Next" or "NextInt64" or "NextBytes" or "NextDouble" or "NextSingle" &&
                    (call.Instance is IParameterReferenceOperation input && Stable(input) ||
                     call.Instance is IFieldReferenceOperation { Field.IsStatic: true } ||
                     call.Instance is IPropertyReferenceOperation { Property.Name: "Shared" } r && AmbientState(r.Property)) &&
                    FrameworkType(type, "System.Random");
            case "Interlocked":
                return method.Name is "Increment" or "Decrement" or "Exchange" or "CompareExchange" or "Add" or "And" or "Or" &&
                    call.Arguments.Length != 0 && call.Arguments[0].Value is IFieldReferenceOperation { Field.IsStatic: true } &&
                    (FrameworkType(type, "System.Threading.Interlocked") ||
                     LibraryType(type, "System.Threading", "System.Threading.Interlocked"));
            default:
                return false;
        }
    }
}
