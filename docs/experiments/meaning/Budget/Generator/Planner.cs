using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

[Generator]
public sealed class Planner : IIncrementalGenerator
{
    private static readonly DiagnosticDescriptor Unsupported = new("PLAN001", "Cannot derive update",
        "{0}", "Plan", DiagnosticSeverity.Error, true);

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        context.RegisterPostInitializationOutput(c => c.AddSource("PlanAttribute.g.cs", """
            [global::System.AttributeUsage(global::System.AttributeTargets.Method)]
            internal sealed class PlanAttribute : global::System.Attribute { }
            """));
        context.RegisterSourceOutput(context.SyntaxProvider.ForAttributeWithMetadataName("PlanAttribute",
            static (_, _) => true, static (c, _) => c), static (c, method) =>
        {
            try { Derive(c, (IMethodSymbol)method.TargetSymbol, method.SemanticModel.Compilation); }
            catch (Refused e)
            {
                c.ReportDiagnostic(Diagnostic.Create(Unsupported, method.TargetNode.GetLocation(), e.Message));
            }
        });
    }

    private sealed class Refused(string message) : Exception(message);
    private static bool Same(ISymbol? a, ISymbol? b) => SymbolEqualityComparer.Default.Equals(a, b);
    private static bool Reads(IOperation op, IParameterSymbol p) =>
        op is IParameterReferenceOperation arg && Same(arg.Parameter, p);

    private static void Derive(SourceProductionContext c, IMethodSymbol method, Compilation compilation)
    {
        var owner = method.ContainingType;
        if (owner.GetMembers(method.Name).Length != 1)
            throw new Refused("Give each planned query a distinct name.");
        if (owner is not { IsStatic: true, Arity: 0, IsFileLocal: false, StaticConstructors.Length: 0,
                ContainingType: null, ContainingNamespace.IsGlobalNamespace: true } ||
            method.Parameters is not [{ Type: INamedTypeSymbol { TypeArguments: [INamedTypeSymbol row] } data }, ..] ||
            !Same(data.OriginalDefinition, compilation.GetTypeByMetadataName("Shared`1")) ||
            row.IsFileLocal || !row.ContainingNamespace.IsGlobalNamespace || row.ContainingType != null)
            throw new Refused("Expected a static partial class and a Shared<T> input.");

        IOperation Body(IMethodSymbol m)
        {
            if (!Same(m.ContainingType, owner) || !m.IsStatic || m.Arity != 0 || m.RefKind != RefKind.None ||
                m.Parameters.Any(p => p.RefKind != RefKind.None) ||
                m.DeclaringSyntaxReferences is not [var syntax] ||
                syntax.GetSyntax() is not MethodDeclarationSyntax { ExpressionBody.Expression: var expr } ||
                compilation.GetSemanticModel(expr.SyntaxTree).GetOperation(expr) is not { } op)
                throw new Refused("Expected a static expression-bodied method.");
            return op;
        }

        var target = method;
        var root = Body(method);
        bool threshold = root is IBinaryOperation { OperatorKind: BinaryOperatorKind.GreaterThan };
        if (threshold)
        {
            if (method.Parameters is not [var rows, { Type.SpecialType: SpecialType.System_Int32 } limit] ||
                method.ReturnType.SpecialType != SpecialType.System_Boolean ||
                root is not IBinaryOperation { OperatorMethod: null, IsLifted: false, RightOperand: var right,
                    LeftOperand: IInvocationOperation { TargetMethod: var max, Arguments: [var input] } } ||
                !Reads(right, limit) || !Reads(input.Value, rows) ||
                max.ReturnType.SpecialType != SpecialType.System_Int32)
                throw new Refused("Expected MaxOfRows(rows) > limit.");
            target = max;
            root = Body(max);
        }
        if (target.Parameters is not [var param] ||
            root is not IInvocationOperation { TargetMethod: var aggregate, Arguments:
                [{ Value: var seq }, { Value: IDelegateCreationOperation { Target: IAnonymousFunctionOperation {
                    Symbol.Parameters: [var item], Body.Operations: [IReturnOperation { ReturnedValue: { } result }] } } }] } ||
            !Same(aggregate.ContainingType, compilation.GetTypeByMetadataName("System.Linq.Enumerable")) ||
            aggregate.ContainingAssembly.Name != "System.Linq" || !Same(root.Type, target.ReturnType) ||
            !Same(item.Type, row) || !Same(data, param.Type))
            throw new Refused("Expected Enumerable.Sum or Max over the input.");
        if (seq is IConversionOperation { IsImplicit: true, Conversion.IsReference: true, OperatorMethod: null } up)
            seq = up.Operand;
        if (!Reads(seq, param)) throw new Refused("The aggregate must read exactly the input.");

        bool total = aggregate.Name == "Sum";
        if (total && !threshold && target.ReturnType.SpecialType == SpecialType.System_Int64 &&
            result is IConversionOperation { OperatorMethod: null, Type.SpecialType: SpecialType.System_Int64,
                Operand.Type.SpecialType: SpecialType.System_Int32 } cast)
            result = cast.Operand;
        else if (aggregate.Name != "Max" || target.ReturnType.SpecialType != SpecialType.System_Int32)
            throw new Refused("Only an Int32 Max or a Sum widened from Int32 to Int64 is supported.");
        if (result is not IInvocationOperation { TargetMethod: var project, Arguments: [var projected] } ||
            !Same(project.ContainingType, owner) || !Same(row, project.Parameters[0].Type) ||
            !Reads(projected.Value, item) || owner.GetMembers(project.Name).Length != 1)
            throw new Refused("Expected a single unambiguous call to a row projection.");
        var proof = new Proof(compilation);
        proof.Inspect(project);
        if (proof.Rejection != null || proof.MayThrow)
            throw new Refused(proof.Rejection ?? "A potentially throwing projection cannot be skipped.");

        string kind = total ? "Sum" : threshold ? "CountAbove" : "Maximum";
        string type = total ? "long" : threshold ? "bool" : "int";
        string read = total ? "state" : threshold ? "state > 0" : "(int)state";
        string name = method.Name;
        string t = row.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
        string snapshot = threshold ? $"Window<{t}, {name}Plan>" : $"Snapshot<{t}, {type}, {name}Plan>";
        string arg = threshold ? "int limit, " : "";
        string bound = threshold ? "limit, " : "";
        c.AddSource($"{owner.Name}.{name}.g.cs", $$"""
            // <auto-generated/>
            static partial class @{{owner.Name}}
            {
                internal readonly struct {{name}}Plan : global::IRule<{{t}}, {{type}}>
                {
                    public static global::Strategy Mode => global::Strategy.{{kind}};
                    public static int Project({{t}} row) => global::@{{owner.Name}}.@{{project.Name}}(row);
                    public static {{type}} Read(long state) => {{read}};
                }
                internal static global::{{snapshot}} Capture{{name}}(
                    global::Shared<{{t}}> rows, {{arg}}int budget)
                    => global::{{snapshot}}.Start(rows, {{bound}}budget);
            }
            """);
    }
}
