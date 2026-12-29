using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;
using System.Linq;

namespace Immutive.Purity;

internal sealed partial class Inspection
{
    private bool Builder(ITypeSymbol? type) =>
        type is INamedTypeSymbol { Name: "StringBuilder" } builder && FrameworkType(builder, "System.Text.StringBuilder");

    private bool FreshBuilder(IOperation operation)
    {
        // A target-typed new has an identity conversion around creation.
        if (operation is IConversionOperation { IsImplicit: true, OperatorMethod: null } cast && Builder(cast.Type))
            operation = cast.Operand;
        return operation is IObjectCreationOperation { Constructor: { } ctor, Initializer: null } &&
            Builder(ctor.ContainingType) && (ctor.Parameters.IsEmpty ||
                ctor.Parameters.Length == 1 && ctor.Parameters[0].Type.SpecialType is
                    SpecialType.System_Int32 or SpecialType.System_String);
    }

    // No StringBuilder is an Input. The only permitted storage is a method
    // local initialized here. All references must be direct receivers, a
    // null test, or the target of lazy initialization with another fresh value.
    private bool LocalBuilder(IOperation operation, IMethodSymbol owner)
    {
        switch (operation)
        {
            case IVariableDeclaratorOperation { Symbol.RefKind: RefKind.None, Initializer: { } init } local
                when Builder(local.Symbol.Type):
                return FreshBuilder(init.Value) || init.Value.ConstantValue is { HasValue: true, Value: null };
            case IConversionOperation { Parent: IVariableInitializerOperation, OperatorMethod: null,
                ConstantValue: { HasValue: true, Value: null } } conversion when Builder(conversion.Type):
                return true;
            case IConversionOperation conversion when FreshBuilder(conversion):
                return true;
            case ILiteralOperation { ConstantValue: { HasValue: true, Value: null }, Parent: IConversionOperation cast }
                when Builder(cast.Type):
                return true;
            case ICoalesceAssignmentOperation { Target: ILocalReferenceOperation target } assignment
                when Builder(target.Type):
                return FreshBuilder(assignment.Value);
            case IIsPatternOperation { Value: ILocalReferenceOperation variable,
                Pattern: IConstantPatternOperation { Value.ConstantValue: { HasValue: true, Value: null } } }
                when Builder(variable.Type):
                return true;
            case IObjectCreationOperation creation when FreshBuilder(creation) &&
                (creation.Parent is IVariableInitializerOperation or ICoalesceAssignmentOperation ||
                 creation.Parent is IConversionOperation { Parent: IVariableInitializerOperation or ICoalesceAssignmentOperation }):
                if (creation.Arguments.Length == 1 && creation.Arguments[0].Parameter?.Type.SpecialType == SpecialType.System_Int32 &&
                    creation.Arguments[0].Value.ConstantValue.Value is not (int and >= 0))
                    Report(PurityAnalyzer.MayThrow, creation.Syntax.GetLocation(), "StringBuilder capacity may be negative");
                return true;
            case ILocalReferenceOperation { Local.RefKind: RefKind.None } reference when Builder(reference.Type) &&
                SymbolEqualityComparer.Default.Equals(reference.Local.ContainingSymbol, owner):
                if (reference.Parent is IIsPatternOperation or ICoalesceAssignmentOperation) return true;
                if (reference.Parent is not IInvocationOperation call || call.Instance != reference) return false;
                if (StableInitializer(reference.Local)?.Value is not BaseObjectCreationExpressionSyntax)
                    Report(PurityAnalyzer.MayThrow, reference.Syntax.GetLocation(), "possibly null StringBuilder");
                return true;
            case IInvocationOperation { Instance: ILocalReferenceOperation or IInvocationOperation } invocation
                when Builder(invocation.TargetMethod.ContainingType):
                var method = invocation.TargetMethod;
                var p = method.Parameters;
                if (method.Name == "Append" && Builder(method.ReturnType))
                {
                    if (invocation.Parent is not IExpressionStatementOperation &&
                        !(invocation.Parent is IInvocationOperation next && next.Instance == invocation)) return false;
                    if (p.Length == 3 && p[0].Type.SpecialType == SpecialType.System_String &&
                        p[1].Type.SpecialType == SpecialType.System_Int32 && p[2].Type.SpecialType == SpecialType.System_Int32)
                        Report(PurityAnalyzer.MayThrow, invocation.Syntax.GetLocation(), "string slice may be out of range");
                    else if (p.Length != 1 || p[0].Type.SpecialType is not (SpecialType.System_String or SpecialType.System_Char))
                        return false;
                }
                else if (method.Name != "ToString" || !p.IsEmpty) return false;
                if (InterceptedQuery(invocation))
                    Report(PurityAnalyzer.Unknown, invocation.Syntax.GetLocation(), "intercepted StringBuilder call");
                return true;
            default:
                return SliceOperation(operation);
        }
    }

    // Character searches do not use the current culture. For IndexOfAny the
    // only additional input admitted here is a directly supplied char literal list.
    private bool SliceOperation(IOperation operation)
    {
        if (operation is IInvocationOperation { TargetMethod: { IsStatic: false,
            ContainingType.SpecialType: SpecialType.System_String, Parameters.Length: 2 } method } call &&
            method.Parameters[1].Type.SpecialType == SpecialType.System_Int32)
        {
            var first = method.Parameters[0].Type;
            if (method.Name == "IndexOf" && first.SpecialType == SpecialType.System_Char ||
                method.Name == "Substring" && first.SpecialType == SpecialType.System_Int32 ||
                method.Name == "IndexOfAny" && first is IArrayTypeSymbol { ElementType.SpecialType: SpecialType.System_Char })
            {
                if (InterceptedQuery(call)) Report(PurityAnalyzer.Unknown, call.Syntax.GetLocation(), "intercepted text call");
                Report(PurityAnalyzer.MayThrow, call.Syntax.GetLocation(), "string or slice may be invalid");
                return true;
            }
        }
        if (operation is IConversionOperation { IsImplicit: true, OperatorMethod: null, Operand: ICollectionExpressionOperation literal })
            operation = literal;
        if (operation is ICollectionExpressionOperation { Type: IArrayTypeSymbol
                { ElementType.SpecialType: SpecialType.System_Char }, ConstructMethod: null } items)
        {
            var parent = items.Parent is IConversionOperation cast ? cast.Parent : items.Parent;
            return parent is IArgumentOperation { Parameter.Ordinal: 0, Parent: IInvocationOperation
                { TargetMethod: { Name: "IndexOfAny", ContainingType.SpecialType: SpecialType.System_String } } } &&
                items.Elements.Length <= remaining && items.Elements.All(e => e.ConstantValue.Value is char);
        }

        if (operation is IDeclarationPatternOperation { MatchesNull: true, InputType.SpecialType: SpecialType.System_String,
            DeclaredSymbol: ILocalSymbol { Type.SpecialType: SpecialType.System_String } }) return true;
        return StringMessage(operation);
    }

    // Only text holes can use the built-in interpolation path here. Keep
    // walking through a thrown message so that hidden state still wins.
    private bool StringMessage(IOperation operation)
    {
        if (operation is IInterpolatedStringOperation { Type.SpecialType: SpecialType.System_String } interpolated)
            return interpolated.Parts.Length <= remaining && interpolated.Parts.All(part => part is
                IInterpolatedStringTextOperation or IInterpolationOperation { Alignment: null, FormatString: null,
                    Expression.Type.SpecialType: SpecialType.System_String });
        if (operation is IInterpolatedStringTextOperation or IInterpolationOperation) return true;
        var fault = operation switch
        {
            IThrowOperation direct => direct,
            IConversionOperation { Parent: IThrowOperation parent } => parent,
            IObjectCreationOperation { Parent: IConversionOperation { Parent: IThrowOperation parent } } => parent,
            _ => null
        };
        if (fault?.Exception is not IConversionOperation { IsImplicit: true, OperatorMethod: null,
                Operand: IObjectCreationOperation { Constructor: { } ctor, Initializer: null, Arguments.Length: 1 } creation } ||
            !FrameworkType(ctor.ContainingType, "System.ArgumentException") ||
            creation.Arguments[0].Value is not IInterpolatedStringOperation { Type.SpecialType: SpecialType.System_String })
            return false;
        if (operation == fault) Report(PurityAnalyzer.MayThrow, fault.Syntax.GetLocation(), "explicit throw");
        return true;
    }
}
