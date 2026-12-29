using Immutive.Purity;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;
using static Microsoft.CodeAnalysis.SpecialType;

public sealed record Key(string Code, ITypeSymbol Type);
public sealed record Decision(string Purity, string Mode, Key[] Keys, string? Replacement = null)
{
    public bool Available => Mode is "scalar" or "success" or "invariant" or "snapshot" or "first" or "loop";
}

// A census counts uncalled declarations too. The generator only screens
// functions with ordinary, statically bound calls in the current compilation.
public sealed class Screen
{
    private readonly Compilation compilation;
    private readonly Contracts contracts;
    private readonly Assumptions assumptions;
    private readonly CancellationToken token;
    public Screen(Compilation source, CancellationToken cancellation)
    {
        compilation = source;
        token = cancellation;
        contracts = new(source.Assembly, source.Assembly.GetTypeByMetadataName("Immutive.Purity.PureAttribute")!);
        assumptions = Assumptions.Read(source,contracts,token);
    }

    internal static bool Visible(ISymbol symbol) =>
        symbol.DeclaredAccessibility is Accessibility.Public or Accessibility.Internal;
    public static bool Signature(IMethodSymbol m) =>
        m.IsStatic && !m.IsGenericMethod && !m.IsExtern && !m.IsAbstract && !m.IsAsync && !m.IsVararg &&
        (m.MethodImplementationFlags & System.Reflection.MethodImplAttributes.Synchronized) == 0 &&
        m.MethodKind == MethodKind.Ordinary && m.RefKind == RefKind.None &&
        m.Parameters.Length is > 0 and <= 6 && m.Parameters.All(p => p.RefKind == RefKind.None && !p.IsParams) &&
        m.ContainingType is { ContainingType:null, IsGenericType:false, IsFileLocal:false, IsExtension:false } &&
        Visible(m) && Visible(m.ContainingType) && m.DeclaringSyntaxReferences.Length == 1 &&
        m.GetAttributes().All(a => a.AttributeClass?.Name is not ("ConditionalAttribute" or "ObsoleteAttribute"));

    public Decision Check(IMethodSymbol method, SemanticModel model)
    {
        Diagnostic? use = null;
        var inspection = new Inspection(compilation, token,contracts,assumptions,d => use=d,model);
        var result = inspection.Check(method,method.Locations[0]);
        string status = use?.Id ?? result?.Id ?? "clean";
        Decision Skip(string reason) => new(status,reason,[]);
        if (!Signature(method)) return Skip("signature");
        if (contracts.Boundary(method) || use != null || status == "PURE001") return Skip("effect/trust");
        if (method.ReturnType.SpecialType == System_String && FirstPart.Body(method,model) is string body)
            return new(status,"first",[],body);
        if (!Inspection.Scalar(method.ReturnType) || method.ReturnType.SpecialType == System_String)
            return Skip("result");
        var syntax = (MethodDeclarationSyntax)method.DeclaringSyntaxReferences.Single().GetSyntax(token);
        if (method.Parameters.All(p => Inspection.Scalar(p.Type)))
        {
            // Keep the entire key if we cannot prove a smaller projection.
            var keys = method.Parameters.Select(p => new Key("p"+p.Ordinal,p.Type)).ToArray();
            if (status is "clean" or "PURE002")
                return new(status,status=="clean" ? "scalar" : "success",keys);
            if (method.ContainingType.StaticConstructors.IsEmpty && model.GetOperation(syntax,token) is { } operation)
            {
                if (NumericParse(operation, compilation)) return new(status,"invariant",keys);
                if (LocalLoop(operation)) return new(status,"loop",keys);
            }
        }
        if (Projection.Try(method,model) is {Length:>0} projected) return new(status,"snapshot",projected);
        return Skip("not proven");
    }

    // Additional proof for the BCL's invariant numeric parsers. Never extend
    // this to dates (missing fields can read the current date) or user providers.
    internal static bool NumericParse(IOperation root, Compilation source)
    {
        var calls = root.Descendants().OfType<IInvocationOperation>().ToArray();
        if (calls is not [var call] || call.TargetMethod is not { IsStatic:true, Name:"Parse" } parse ||
            parse.ContainingType.SpecialType is not (System_Int32 or System_Int64 or System_Decimal or System_Double) ||
            call.Parent is not IReturnOperation ||
            !call.Arguments.Any(a => a.Value is IConversionOperation { Operand:IPropertyReferenceOperation p } &&
                p.Property is { Name:"InvariantCulture", IsStatic:true } &&
                SymbolEqualityComparer.Default.Equals(p.Property.ContainingType,source.GetTypeByMetadataName("System.Globalization.CultureInfo")) &&
                SymbolEqualityComparer.Default.Equals(p.Property.ContainingAssembly,source.GetSpecialType(System_Object).ContainingAssembly))) return false;
        return root.Descendants().All(op => op switch {
            IBlockOperation or IReturnOperation or IInvocationOperation or IArgumentOperation or IParameterReferenceOperation => true,
            IConversionOperation c => c.OperatorMethod == null && c.Conversion.IsReference,
            IPropertyReferenceOperation prop => prop.Property.Name == "InvariantCulture" && prop.Instance == null &&
                SymbolEqualityComparer.Default.Equals(prop.Property.ContainingType,source.GetTypeByMetadataName("System.Globalization.CultureInfo")),
            _ => false
        });
    }

    // Closed local grammar for counters, loops and indexing immutable strings.
    // Excludes user conversions, captures, dispatch, reference writes and ambient state.
    private static bool LocalLoop(IOperation root)
    {
        static bool Plain(ITypeSymbol? t) => t?.SpecialType is System_Int32 or System_Boolean or System_Char or System_String;
        return root.Descendants().All(op => op switch {
            IBlockOperation or IReturnOperation or IExpressionStatementOperation or IConditionalOperation or
            IForLoopOperation or IWhileLoopOperation or IVariableDeclarationGroupOperation or
            IVariableDeclarationOperation or IVariableInitializerOperation => true,
            IVariableDeclaratorOperation v => Plain(v.Symbol.Type) && v.Symbol.RefKind == RefKind.None,
            IIncrementOrDecrementOperation inc => inc.OperatorMethod == null && inc.Target is ILocalReferenceOperation,
            ISimpleAssignmentOperation a => !a.IsRef && a.Target is ILocalReferenceOperation,
            IBinaryOperation b => b.OperatorMethod == null && Plain(b.Type) && b.Type!.SpecialType != System_String,
            IUnaryOperation u => u.OperatorMethod == null && Plain(u.Type),
            IPropertyReferenceOperation p => p.Property.ContainingType.SpecialType == System_String &&
                (p.Property.IsIndexer || p.Property.Name == "Length"),
            IInvocationOperation i => i.TargetMethod is {IsStatic:true} m &&
                (m.ContainingType.SpecialType == System_String && m.Name == "IsNullOrEmpty" ||
                 m.ContainingType.SpecialType == System_Char && m.Name == "IsDigit" && m.Parameters.Length == 1),
            IArgumentOperation => true,
            IConversionOperation c => c.OperatorMethod == null && Plain(c.Type),
            IDefaultValueOperation or IParameterReferenceOperation or ILocalReferenceOperation or ILiteralOperation => Plain(op.Type),
            _ => false
        });
    }
}
