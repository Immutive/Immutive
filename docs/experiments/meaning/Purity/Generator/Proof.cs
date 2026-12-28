using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

// A closed subset: no calls justified by attributes. Unknown operations stop the proof.
// A deterministic exception is compatible with purity, but may prevent reordering.
internal sealed class Proof(Compilation compilation)
{
    private readonly HashSet<IMethodSymbol> done = new(SymbolEqualityComparer.Default);
    private readonly HashSet<IMethodSymbol> visiting = new(SymbolEqualityComparer.Default);
    private readonly HashSet<IPropertySymbol> reads = new(SymbolEqualityComparer.Default);
    private readonly List<string> path = [];

    public string? Rejection { get; private set; }
    public bool MayThrow { get; private set; }
    public IEnumerable<IPropertySymbol> Reads => reads;

    private void Reject(string reason) => Rejection ??= string.Join(" -> ", path.Append(reason));

    private static bool Scalar(ITypeSymbol? type) => type?.SpecialType is SpecialType.System_Int32
        or SpecialType.System_Int64 or SpecialType.System_Boolean or SpecialType.System_Decimal;

    private static bool Row(ITypeSymbol? type) =>
        type is INamedTypeSymbol { IsReadOnly: true, IsValueType: true, IsRecord: true, Arity: 0,
            DeclaringSyntaxReferences: [var source], StaticConstructors.Length: 0 } record &&
        source.GetSyntax() is RecordDeclarationSyntax { ParameterList: not null, AttributeLists.Count: 0 } &&
        record.GetMembers().OfType<IFieldSymbol>().All(f => f.IsStatic || Scalar(f.Type));

    // For a LINQ selector, only the lambda's own parameter may supply input.
    public void Inspect(IOperation expression)
    {
        var model = compilation.GetSemanticModel(expression.Syntax.SyntaxTree);
        if (model.GetEnclosingSymbol(expression.Syntax.SpanStart) is not IMethodSymbol owner ||
            owner.ContainingType.StaticConstructors.Length != 0)
            Reject("unknown scope or type initializer");
        else Visit(expression, owner);
    }

    public void Inspect(IMethodSymbol method)
    {
        if (Rejection != null || done.Contains(method)) return;
        if (!visiting.Add(method)) { Reject($"recursive call to {method.Name}"); return; }
        path.Add($"{method.ContainingType.Name}.{method.Name}");
        if (method.ContainingType.StaticConstructors.Length != 0)
            Reject("type initializer may perform effects");
        else if (!(method.IsStatic && method.MethodKind == MethodKind.Ordinary ||
                   method.MethodKind == MethodKind.PropertyGet && Row(method.ContainingType)) ||
                 method.IsGenericMethod || method.IsVirtual || method.IsAbstract || method.IsAsync ||
                 method.IsExtern || method.RefKind != RefKind.None || !Scalar(method.ReturnType) ||
                 method.Parameters.Any(p => p.RefKind != RefKind.None || !(Scalar(p.Type) || Row(p.Type))))
            Reject("unsupported signature or dispatch");
        else if (method.DeclaringSyntaxReferences is not [var source] ||
                 !compilation.ContainsSyntaxTree(source.SyntaxTree) ||
                 compilation.GetSemanticModel(source.SyntaxTree).GetOperation(source.GetSyntax()) is not { } body)
            Reject("no verifiable source body");
        else
            Visit(body, method);
        path.RemoveAt(path.Count - 1);
        visiting.Remove(method);
        if (Rejection == null) done.Add(method);
    }

    // Every sum, difference or product of two Int32 values fits in Int64
    // and in Decimal. The widening must occur BEFORE the arithmetic.
    private static bool WideEnough(IBinaryOperation op)
    {
        static bool FromInt(IOperation term) =>
            term.Type?.SpecialType == SpecialType.System_Int32 ||
            term is IConversionOperation { OperatorMethod: null, Type.SpecialType:
                SpecialType.System_Int64 or SpecialType.System_Decimal } cast && FromInt(cast.Operand);

        return op.Type?.SpecialType is SpecialType.System_Int64 or SpecialType.System_Decimal &&
            FromInt(op.LeftOperand) && FromInt(op.RightOperand);
    }

    private void Visit(IOperation op, IMethodSymbol owner)
    {
        if (Rejection != null) return;
        switch (op)
        {
            case IMethodBodyOperation or IBlockOperation or IReturnOperation or IExpressionStatementOperation:
            case IVariableDeclarationGroupOperation or IVariableDeclarationOperation or IVariableInitializerOperation:
            case IVariableDeclaratorOperation { Symbol.RefKind: RefKind.None } decl when Scalar(decl.Symbol.Type):
            case ISimpleAssignmentOperation { IsRef: false, Target: ILocalReferenceOperation }:
            case IConditionalOperation { IsRef: false, Condition.Type.SpecialType: SpecialType.System_Boolean }:
                break;

            case ILiteralOperation or IFieldReferenceOperation { Field.IsConst: true } when Scalar(op.Type):
                return;
            case IParameterReferenceOperation p when p.Parameter.RefKind == RefKind.None &&
                SymbolEqualityComparer.Default.Equals(p.Parameter.ContainingSymbol, owner) &&
                (Scalar(op.Type) || Row(op.Type)):
                return;
            case ILocalReferenceOperation l when l.Local.RefKind == RefKind.None &&
                SymbolEqualityComparer.Default.Equals(l.Local.ContainingSymbol, owner) && Scalar(op.Type):
                return;
            case IInstanceReferenceOperation when owner.MethodKind == MethodKind.PropertyGet && Row(op.Type):
                return;
            case IPropertyReferenceOperation { Instance: not null, Property: { IsStatic: false,
                    IsIndexer: false, GetMethod: { } getter } property }
                    when Row(property.ContainingType) && Scalar(property.Type):
                if (property.DeclaringSyntaxReferences is [var source] && source.GetSyntax() is ParameterSyntax)
                    reads.Add(property);
                else
                    Inspect(getter);
                break;

            case IInvocationOperation { Instance: null, IsVirtual: false } call when call.TargetMethod.IsStatic:
                Inspect(call.TargetMethod);
                break;
            case IArgumentOperation { ArgumentKind: ArgumentKind.Explicit, Parameter.RefKind: RefKind.None,
                    InConversion.IsUserDefined: false, OutConversion.IsUserDefined: false }:
                break;

            // C# 14 extension operator true is an implicit IUnaryOperation with a method.
            case IUnaryOperation { OperatorMethod: null, IsLifted: false } unary when Scalar(op.Type):
                MayThrow |= unary.IsChecked && unary.OperatorKind == UnaryOperatorKind.Minus;
                break;
            case IBinaryOperation { OperatorMethod: null, IsLifted: false } binary when Scalar(op.Type):
                MayThrow |= binary.OperatorKind is BinaryOperatorKind.Divide or BinaryOperatorKind.Remainder ||
                    (binary.IsChecked || op.Type!.SpecialType == SpecialType.System_Decimal) &&
                    binary.OperatorKind is BinaryOperatorKind.Add or BinaryOperatorKind.Subtract or BinaryOperatorKind.Multiply &&
                    !WideEnough(binary);
                break;
            case IConversionOperation { OperatorMethod: null, Conversion.IsUserDefined: false } cast
                when Scalar(cast.Operand.Type) && Scalar(op.Type):
                MayThrow |= !cast.Conversion.IsIdentity &&
                    (cast.Operand.Type!.SpecialType == SpecialType.System_Decimal ||
                     cast.IsChecked && cast.Operand.Type.SpecialType == SpecialType.System_Int64 &&
                     op.Type!.SpecialType == SpecialType.System_Int32);
                break;
            default:
                Reject($"unverified {op.Kind} '{op.Syntax}'");
                return;
        }
        foreach (var child in op.ChildOperations) Visit(child, owner);
    }
}
