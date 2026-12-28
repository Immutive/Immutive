using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

public sealed partial class DeriveGenerator
{
    // The #290 scalar generator still handles ordinary classes. Here a single
    // aggregate becomes one typed snapshot, with a specialised cache below it.
    static partial void TryAggregate(SourceProductionContext context, GeneratorAttributeSyntaxContext target, ref bool handled)
    {
        var type = (ClassDeclarationSyntax)target.TargetNode;
        var model = target.SemanticModel;
        if (type.Members is not [MethodDeclarationSyntax { ExpressionBody.Expression: InvocationExpressionSyntax expr } method] ||
            model.GetOperation(expr) is not IInvocationOperation { TargetMethod.Name: "Sum" } sum)
            return;
        handled = true;
        var owner = (INamedTypeSymbol)target.TargetSymbol;
        var compilation = model.Compilation;
        if (model.GetDeclaredSymbol(method) is not { IsStatic: true, RefKind: RefKind.None, Arity: 0,
                Parameters: [{ RefKind: RefKind.None, Type: INamedTypeSymbol order } parameter] } function ||
            function.Name != "Total" || method.AttributeLists.Count != 0 ||
            !PlainRecord(order) || owner.StaticConstructors.Length != 0 ||
            sum.Type?.SpecialType is not (SpecialType.System_Int64 or SpecialType.System_Decimal) ||
            !Same(function.ReturnType, sum.Type) || !Same(sum.TargetMethod.ContainingType,
                compilation.GetTypeByMetadataName("System.Linq.Enumerable")) ||
            sum.TargetMethod.ContainingAssembly.Name != "System.Linq" ||
            sum.Arguments is not [var sequence, { Value: IDelegateCreationOperation { Target:
                IAnonymousFunctionOperation { Symbol.Parameters: [var item], Body.Operations:
                    [IReturnOperation { ReturnedValue: { } body }] } } }])
            throw new Rejected(method, "Expected one static long/decimal Total(Order order) => order.Lines.Sum(x => ...).");

        IOperation source = sequence.Value;
        if (source is IConversionOperation { Conversion.IsReference: true, IsImplicit: true, OperatorMethod: null } upcast)
            source = upcast.Operand;
        if (source is not IPropertyReferenceOperation { Instance: IParameterReferenceOperation root,
                Type: INamedTypeSymbol { TypeArguments: [INamedTypeSymbol row] } shared } property ||
            !Same(parameter, root.Parameter) || !Same(property.Property.ContainingType, order) ||
            !Same(shared.OriginalDefinition, compilation.GetTypeByMetadataName("Shared`1")) ||
            !Same(row, item.Type) || !Same(body.Type, sum.Type) || row.IsFileLocal ||
            row is not { IsReadOnly: true, IsRecord: true, IsValueType: true, Arity: 0, StaticConstructors.Length: 0 } ||
            row.DeclaringSyntaxReferences is not [var line] || line.GetSyntax() is not RecordDeclarationSyntax
                { ParameterList: { } fields, AttributeLists.Count: 0 } ||
            fields.Parameters.Any(p => p.AttributeLists.Count != 0))
            throw new Rejected(expr, "Only direct Shared<T> properties of positional immutable orders are supported.");

        var proof = new Proof(compilation);
        proof.Inspect(body);
        if (proof.Rejection != null)
        {
            context.ReportDiagnostic(Diagnostic.Create(PurityGenerator.Unknown, body.Syntax.GetLocation(), proof.Rejection));
            return;
        }

        var reads = proof.Reads.OrderBy(p => p.Name, StringComparer.Ordinal).ToArray();
        if (reads.Any(p => !Same(p.ContainingType, row)))
            throw new Rejected(expr, "Nested records are not yet supported.");
        static string Compare(IPropertySymbol[] properties) => properties.Length == 0 ? "true" :
            string.Join(" && ", properties.Select(p => p.Type.SpecialType == SpecialType.System_Decimal
                ? $"global::MoneySum.Identical(a.@{p.Name}, b.@{p.Name})"
                : $"a.@{p.Name} == b.@{p.Name}"));

        string equivalent = Compare(reads);
        // A cheap pure flag can specialise the dependency key for each row.
        // Never run a potentially throwing test speculatively.
        if (body is IConditionalOperation { Condition: IPropertyReferenceOperation
                { Instance: IParameterReferenceOperation receiver, Property: var flag },
                WhenFalse: { } no } choose && Same(receiver.Parameter, item) &&
            flag.DeclaringSyntaxReferences is [var field] && field.GetSyntax() is ParameterSyntax)
        {
            string Branch(IOperation branch)
            {
                var check = new Proof(compilation);
                check.Inspect(branch);
                return check.Rejection == null ? Compare(check.Reads.OrderBy(p => p.Name, StringComparer.Ordinal).ToArray())
                    : throw new Rejected(branch.Syntax, check.Rejection);
            }
            equivalent = $"a.@{flag.Name} == b.@{flag.Name} && (a.@{flag.Name} ? ({Branch(choose.WhenTrue)}) : ({Branch(no)}))";
        }
        string selector = Project(body, item);
        bool money = sum.Type.SpecialType == SpecialType.System_Decimal;
        string amount = money ? "decimal" : "long";
        string result = money ? "global::MoneySum" : "global::CheckedSum";
        string plan = $"global::Fold<{Name(row)}, {result}>";
        string nameSpace = owner.ContainingNamespace.IsGlobalNamespace ? "" : $"namespace {owner.ContainingNamespace.ToDisplayString()};";
        string readNames = string.Join(", ", reads.Select(p => p.Name));
        string same = money ? "global::MoneySum.Identical(Total, other.Total)" : "Total == other.Total";
        string sequential = money ? "!cache.Value.Safe" : "false";
        context.AddSource(owner.ToDisplayString() + ".Sum.g.cs", $$"""
            // <auto-generated/>
            #nullable enable
            {{nameSpace}}
            static partial class @{{owner.Name}}
            {
                public const string Reads = "{{readNames}}";
                public const bool SelectorMayThrow = {{(proof.MayThrow ? "true" : "false")}};
                internal static {{result}} Project({{Name(row)}} item) => {{result}}.Of({{selector}});
                internal static bool Equivalent({{Name(row)}} a, {{Name(row)}} b) => {{equivalent}};
                public static Snapshot Capture({{Name(order)}} value) => new(value, null);
                public sealed class Snapshot
                {
                    private readonly {{plan}} cache;
                    public {{amount}} Total { get; }
                    public global::FoldStats Stats => cache.Stats;
                    public bool SequentialFallback { get; }
                    public bool Changed { get; }
                    public Snapshot Update({{Name(order)}} next) => new(next, this);
                    public bool SameTotal(Snapshot other) => {{same}};
                    internal Snapshot({{Name(order)}} value, Snapshot? prior)
                    {
                        var lines = value.@{{property.Property.Name}};
                        global::System.ArgumentNullException.ThrowIfNull(lines, "source");
                        try
                        {
                            cache = prior == null
                                ? {{plan}}.Capture(lines, Project, {{result}}.Combine, Equivalent)
                                : prior.cache.Update(lines);
                        }
                        catch (global::System.ArithmeticException)
                        {
                            // An earlier *addition* may fail before this selector. Recover
                            // the first exception in exactly the order of the user's LINQ.
                            _ = @{{owner.Name}}.Total(value);
                            throw;
                        }
                        SequentialFallback = {{sequential}};
                        Total = SequentialFallback ? @{{owner.Name}}.Total(value) : cache.Value.Value;
                        Changed = prior == null || !SameTotal(prior);
                    }
                }
            }
            """);

        static bool PlainRecord(INamedTypeSymbol t) =>
            t is { IsReadOnly: true, IsValueType: true, IsRecord: true, IsFileLocal: false, Arity: 0,
                DeclaringSyntaxReferences: [var decl] } &&
            decl.GetSyntax() is RecordDeclarationSyntax { ParameterList: { } args, Members.Count: 0,
                AttributeLists.Count: 0, BaseList: null } && args.Parameters.All(p => p.AttributeLists.Count == 0);
    }

    private static bool Same(ISymbol? x, ISymbol? y) => SymbolEqualityComparer.Default.Equals(x, y);
    private static string Name(ISymbol symbol) => symbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

    // Reconstruct the checked, bound operations. Never paste the lambda into a
    // different using/alias context. More complex code can live in a proved helper.
    private static string Project(IOperation expression, IParameterSymbol item)
    {
        string Emit(IOperation op) => op switch
        {
            IParameterReferenceOperation p when Same(p.Parameter, item) => "item",
            IPropertyReferenceOperation { Instance: { } receiver } p => $"({Emit(receiver)}).@{p.Property.Name}",
            IConversionOperation { Type: { } t } c => Context(c.IsChecked, $"({Name(t)})({Emit(c.Operand)})"),
            ILiteralOperation l when l.Syntax is LiteralExpressionSyntax lit => lit.Token.Text,
            IBinaryOperation b when b.Syntax is BinaryExpressionSyntax bin =>
                Context(b.IsChecked, $"({Emit(b.LeftOperand)} {bin.OperatorToken.Text} {Emit(b.RightOperand)})"),
            IUnaryOperation u when u.Syntax is PrefixUnaryExpressionSyntax unary =>
                Context(u.IsChecked, $"({unary.OperatorToken.Text} {Emit(u.Operand)})"),
            IConditionalOperation { WhenFalse: { } other } q => $"({Emit(q.Condition)} ? {Emit(q.WhenTrue)} : {Emit(other)})",
            IInvocationOperation call when call.Arguments is [{ Value: IParameterReferenceOperation parameter }] &&
                Same(parameter.Parameter, item) && !call.TargetMethod.IsExtensionMethod &&
                Same(call.TargetMethod.Parameters[0].Type, item.Type) && !call.TargetMethod.ContainingType.IsFileLocal =>
                $"{Name(call.TargetMethod.ContainingType)}.@{call.TargetMethod.Name}(item)",
            _ => throw new Rejected(op.Syntax, "Unsupported selector. Extract a pure static helper taking the row.")
        };
        return Emit(expression);
        static string Context(bool check, string code) => $"{(check ? "checked" : "unchecked")}({code})";
    }
}
