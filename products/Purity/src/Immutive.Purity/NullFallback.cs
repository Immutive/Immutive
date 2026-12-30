using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace Immutive.Purity;

internal sealed partial class Inspection
{
    // No value can escape through a method whose sole return is the null
    // literal. Prove that exact body, never the receiver or argument types.
    // Initialization, dispatch, call arguments and dereferences are checked
    // independently. Preserve the ordinary body walk and its operation cost.
    private IOperation? NullFallback(IMethodSymbol method)
    {
        if (method is not { MethodKind: MethodKind.Ordinary, IsOverride: false,
                ReturnNullableAnnotation: NullableAnnotation.Annotated, RefKind: RefKind.None,
                ReturnType.TypeKind: TypeKind.Class or TypeKind.Interface } ||
            method.ReturnType.SpecialType == SpecialType.System_String ||
            method.Parameters.Length > 32 ||
            SourceBody(method) is not IMethodBodyOperation source ||
            (source.BlockBody ?? source.ExpressionBody) is not { Operations.Length: 1 } block ||
            block.Operations[0] is not IReturnOperation { ReturnedValue: IConversionOperation value } ||
            !NullLiteral(value) || !SymbolEqualityComparer.Default.Equals(value.Type, method.ReturnType))
            return null;
        foreach (var p in method.Parameters)
            if (p.RefKind != RefKind.None) return null;
        (limitedReads ??= []).Add(value);
        return source;
    }

    private static bool NullLiteral(IOperation op) =>
        op is IConversionOperation { IsImplicit: true, OperatorMethod: null, Conversion.IsUserDefined: false,
            Operand: ILiteralOperation { Type: null, ConstantValue: { HasValue: true, Value: null } } };
}
