using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;
using Immutive.Purity;

// Optional experiment. The application must own the object for the duration
// of a call. Re-read the scalar fields on every subsequent invocation.
internal static class Projection
{
    public static Key[]? Try(IMethodSymbol entry,SemanticModel model)
    {
        if (entry.Parameters is not [{Type:INamedTypeSymbol { TypeKind:TypeKind.Class, IsGenericType:false } dto}] ||
            dto.SpecialType != SpecialType.None || !Screen.Visible(dto) || dto.ContainingType != null ||
            dto.IsFileLocal || entry.ReturnType.SpecialType != SpecialType.System_Boolean) return null;
        var keys = new SortedDictionary<string,Key>(StringComparer.Ordinal);
        var seen = new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default);
        bool Check(IMethodSymbol m)
        {
            if (seen.Count >= 24 || !seen.Add(m) || m.RefKind != RefKind.None ||
                (m.MethodImplementationFlags & System.Reflection.MethodImplAttributes.Synchronized) != 0 || !m.IsStatic || m.IsGenericMethod || m.ReturnType.SpecialType != SpecialType.System_Boolean ||
                !m.ContainingType.StaticConstructors.IsEmpty || m.Parameters is not [{ RefKind:RefKind.None } param] ||
                !SymbolEqualityComparer.Default.Equals(param.Type,dto) || m.DeclaringSyntaxReferences is not [var decl] ||
                model.Compilation.GetSemanticModel(decl.SyntaxTree).GetOperation(decl.GetSyntax()) is not { } root) return false;
            foreach (var op in root.Descendants())
            {
                switch (op)
                {
                    case IBlockOperation or IReturnOperation or IConditionalOperation or IVariableDeclarationGroupOperation or
                        IVariableDeclarationOperation or IVariableDeclaratorOperation or IVariableInitializerOperation or
                        ILocalReferenceOperation or IParameterReferenceOperation or ILiteralOperation or IArgumentOperation: break;
                    case IBinaryOperation { OperatorMethod:null } or IUnaryOperation { OperatorMethod:null }: break;
                    case IConversionOperation { OperatorMethod:null } c when !c.IsChecked: break;
                    case IFieldReferenceOperation { Field.IsConst:true }: break;
                    case IPropertyReferenceOperation { Instance:IParameterReferenceOperation } p when Property(p.Property): break;
                    case IInvocationOperation { Arguments:[{Value:IParameterReferenceOperation}] } i when Check(i.TargetMethod): break;
                    default: return false;
                }
            }
            return true;
        }

        bool Property(IPropertySymbol p)
        {
            if (p.IsStatic || p.IsVirtual || p.IsOverride || p.IsAbstract || p.IsIndexer ||
                !SymbolEqualityComparer.Default.Equals(p.ContainingType,dto) ||
                p.DeclaringSyntaxReferences is not [var decl] || decl.GetSyntax() is not PropertyDeclarationSyntax prop ||
                !Inspection.Scalar(p.Type) || p.GetMethod == null || !Screen.Visible(p.GetMethod) ||
                (p.GetMethod.MethodImplementationFlags & System.Reflection.MethodImplAttributes.Synchronized) != 0) return false;
            var get = prop.AccessorList?.Accessors.FirstOrDefault(a=>a.Keyword.ValueText=="get");
            if (get is {Body:null,ExpressionBody:null} && !get.SemicolonToken.IsMissing && !p.IsPartialDefinition &&
                p.PartialDefinitionPart == null && !p.GetMethod.IsExtern)
            {
                keys[p.Name] = new Key($"(p0 is null ? default : p0.@{p.Name})",p.Type);
                return true;
            }
            // A non-virtual cast-only enum view of an auto-property.
            return p.Type.TypeKind == TypeKind.Enum && get?.ExpressionBody is { } expr &&
                model.Compilation.GetSemanticModel(decl.SyntaxTree).GetOperation(expr.Expression) is
                IConversionOperation { OperatorMethod:null, IsChecked:false, Operand:IPropertyReferenceOperation
                { Instance:IInstanceReferenceOperation, Property:var stored } } &&
                stored.Type.SpecialType == SpecialType.System_Int32 && Property(stored);
        }

        if (!Check(entry) || keys.Count is 0 or > 6) return null;
        return [new Key("(p0 is null)",model.Compilation.GetSpecialType(SpecialType.System_Boolean)),.. keys.Values];
    }
}
