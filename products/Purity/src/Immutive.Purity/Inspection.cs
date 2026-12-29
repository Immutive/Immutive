using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;

namespace Immutive.Purity;

// Each marked method has its own search. Neither verdicts nor symbols survive an edit.
internal sealed partial class Inspection(Compilation compilation, CancellationToken token,
    Contracts contracts, Assumptions assumptions, System.Action<Diagnostic> reportUse)
{
    private readonly HashSet<IMethodSymbol> visiting = new(SymbolEqualityComparer.Default);
    private readonly HashSet<IMethodSymbol> visited = new(SymbolEqualityComparer.Default);
    private readonly Dictionary<ISymbol, DataFlowAnalysis?> flows = new(SymbolEqualityComparer.Default);
    private readonly List<string> path = [];
    private Diagnostic? result;
    private Location root = Location.None;
    private Location firstCall = Location.None;
    private int remaining = 4096;

    public Diagnostic? Check(IMethodSymbol method, Location entry)
    {
        root = entry;
        Inspect(method, entry, 0);
        return result;
    }

    // A single actionable finding per entry point. Keep searching after an unsupported
    // expression so it cannot hide a known effect elsewhere in the same calculation.
    private void Report(DiagnosticDescriptor rule, Location site, string reason)
    {
        if (result != null && (result.Descriptor == PurityAnalyzer.Effect ||
            result.Descriptor == rule || rule == PurityAnalyzer.MayThrow)) return;
        // In assembly mode each method has its own obligation. Anchor an
        // indirect finding at this caller's edge so live document analysis
        // can show it even when the body is in a different or generated file.
        bool indirect = contracts.PureByDefault && path.Count > 1 && !site.Equals(firstCall);
        result = Diagnostic.Create(rule, indirect ? firstCall : site, contracts.Severity(rule),
            additionalLocations: indirect ? [site, root] : path.Count > 1 ? [root] : null,
            properties: null, messageArgs: [string.Join(" -> ", path), reason]);
    }

    internal static bool Scalar(ITypeSymbol? type) => type?.SpecialType is
        SpecialType.System_Boolean or SpecialType.System_Int32 or SpecialType.System_Int64 or
        SpecialType.System_Decimal or SpecialType.System_String || type?.TypeKind == TypeKind.Enum;

    private void Inspect(IMethodSymbol method, Location site, int depth)
    {
        method = method.PartialImplementationPart ?? method;
        if (visited.Contains(method)) return;
        if (path.Count == 1) firstCall = site;
        path.Add(method.ContainingType.Name + "." + (method.AssociatedSymbol?.Name ?? method.Name));
        if (!visiting.Add(method))
        {
            Report(PurityAnalyzer.Unknown, site, "recursive call");
            path.RemoveAt(path.Count - 1);
            return;
        }

        if ((method.MethodImplementationFlags & MethodImplAttributes.Synchronized) != 0)
            Report(PurityAnalyzer.Unknown, site, "implicit synchronization");
        if (method.ContainingType.StaticConstructors.Length != 0)
            Report(PurityAnalyzer.Unknown, site, "type initialization may have effects");

        if (method.MethodKind is not (MethodKind.Ordinary or MethodKind.PropertyGet) ||
            !method.IsStatic && !Receiver(method) ||
            method.IsGenericMethod || method.IsVirtual || method.IsAbstract || method.IsAsync ||
            method.IsExtern || method.RefKind != RefKind.None || !Scalar(method.ReturnType) ||
            method.Parameters.Any(p => p.RefKind != RefKind.None || !Input(p.Type)))
            Report(PurityAnalyzer.Unknown, site, "unsupported signature or dispatch");
        else if (method.DeclaringSyntaxReferences is not { Length: 1 } sources ||
                 !compilation.ContainsSyntaxTree(sources[0].SyntaxTree) ||
                 compilation.GetSemanticModel(sources[0].SyntaxTree).GetOperation(sources[0].GetSyntax(token), token) is not { } body)
            Report(PurityAnalyzer.Unknown, site, "no source body in this compilation");
        else
            Visit(body, method, depth);

        visiting.Remove(method);
        visited.Add(method);
        path.RemoveAt(path.Count - 1);
    }

    // Walk children in source order with one enumerator per level. Keeping
    // the large operation switch off the recursive call chain matters on
    // Windows, where the analyzer worker can have a small native stack.
    private readonly Stack<IOperation.OperationList.Enumerator> children = new();

    private void Visit(IOperation op, IMethodSymbol owner, int depth)
    {
        // A helper or an inline lambda may reenter this visitor. Leave all
        // of its caller's enumerators untouched.
        int start = children.Count;
        while (true)
        {
            token.ThrowIfCancellationRequested();
            int level = depth + children.Count - start;
            if (--remaining < 0 || level >= 128)
                Report(PurityAnalyzer.Unknown, op.Syntax.GetLocation(), "analysis limit reached");
            else if (op is IInvocationOperation query && TrySequence(query, owner, level))
            {
                // The query visitor owns its source and lambda bodies.
            }
            else if (Examine(op, owner, out var target))
            {
                if (target != null) Inspect(target, op.Syntax.GetLocation(), level + 1);
                if (op.ChildOperations.Count != 0) children.Push(op.ChildOperations.GetEnumerator());
            }

            // Even after the highest-priority finding, audit later assumptions.
            while (true)
            {
                if (children.Count == start) return;
                var iterator = children.Pop();
                if (remaining < 0 || assumptions.IsEmpty && result?.Descriptor == PurityAnalyzer.Effect ||
                    !iterator.MoveNext()) continue;
                children.Push(iterator);
                op = iterator.Current;
                break;
            }
        }
    }

    // Return whether to descend, and defer following a source call until
    // this frame has returned.
    private bool Examine(IOperation op, IMethodSymbol owner, out IMethodSymbol? target)
    {
        target = null;
        if (op is IParameterReferenceOperation capture && CapturedInput(capture, owner)) return false;
        switch (op)
        {
            case IMethodBodyOperation or IBlockOperation or IReturnOperation or IExpressionStatementOperation:
            case IVariableDeclarationGroupOperation or IVariableDeclarationOperation or IVariableInitializerOperation:
            case IVariableDeclaratorOperation { Symbol.RefKind: RefKind.None } decl when Scalar(decl.Symbol.Type):
            case ISimpleAssignmentOperation { IsRef: false, Target: ILocalReferenceOperation }:
            case IConditionalOperation { IsRef: false, Condition.Type.SpecialType: SpecialType.System_Boolean }:
            case ICoalesceOperation { Type.SpecialType: SpecialType.System_String, ValueConversion.IsUserDefined: false }:
            // For s?.Length ?? fallback, visit both the string expression and the
            // fallback. Only the conditional access instance is known non-null.
            case ICoalesceOperation { Value: IConditionalAccessOperation, ValueConversion.IsUserDefined: false,
                Type.SpecialType: SpecialType.System_Int32 or SpecialType.System_Int64 }:
            case IConditionalAccessOperation { Operation.Type.SpecialType: SpecialType.System_String,
                WhenNotNull: IPropertyReferenceOperation { Property.Name: "Length", Instance: IConditionalAccessInstanceOperation } }:
            case IIsPatternOperation pattern when Scalar(pattern.Value.Type) || Row(pattern.Value.Type):
            case INegatedPatternOperation or IBinaryPatternOperation:
            case IConstantPatternOperation literal when Scalar(literal.Value.Type):
                break;
            // nameof does not evaluate its operand. A throw expression has an implicit
            // conversion to its surrounding type, but never supplies a value.
            case IConstantPatternOperation { Value.ConstantValue: { HasValue: true, Value: null } }:
            case INameOfOperation:
            case IConditionalAccessInstanceOperation { Type.SpecialType: SpecialType.System_String }:
            case IConversionOperation { OperatorMethod: null, Type.SpecialType: SpecialType.System_String,
                Operand: ILiteralOperation { Type: null, ConstantValue: { HasValue: true, Value: null } } }:
                return false;
            case IConversionOperation { IsImplicit: true, OperatorMethod: null, Operand: IThrowOperation }:
                break;
            case IThrowOperation fault when KnownException(fault.Exception):
                Report(PurityAnalyzer.MayThrow, op.Syntax.GetLocation(), "explicit throw");
                return false;
            case ILiteralOperation or IDefaultValueOperation when Scalar(op.Type):
            case IFieldReferenceOperation { Field.IsConst: true } when Scalar(op.Type):
            case IFieldReferenceOperation empty when CoreLibrary.IsEmptyField(empty.Field):
                return false;
            case IParameterReferenceOperation p when p.Parameter.RefKind == RefKind.None &&
                SymbolEqualityComparer.Default.Equals(p.Parameter.ContainingSymbol, owner) && Input(op.Type):
            case ILocalReferenceOperation l when l.Local.RefKind == RefKind.None &&
                SymbolEqualityComparer.Default.Equals(l.Local.ContainingSymbol, owner) && Scalar(op.Type):
            case IInstanceReferenceOperation { ReferenceKind: InstanceReferenceKind.ContainingTypeInstance }
                when !owner.IsStatic && owner.MethodKind != MethodKind.AnonymousFunction && Row(op.Type):
                return false;
            case IFieldReferenceOperation { Field: { IsStatic: true, IsReadOnly: false, IsConst: false } field }:
                State(op, field);
                return false;
            case IFieldReferenceOperation { Field: { IsStatic: false, IsReadOnly: true } field } read
                when Row(field.ContainingType) && Input(field.Type):
                CheckNull(read, read.Instance);
                break;
            case IPropertyReferenceOperation { Property.GetMethod: { } get } access when contracts.Boundary(get):
                ReportBoundary(access, get);
                break;
            case IInvocationOperation invocationAtBoundary when contracts.Boundary(invocationAtBoundary.TargetMethod):
                ReportBoundary(invocationAtBoundary, invocationAtBoundary.TargetMethod);
                break;
            case IPropertyReferenceOperation flag when SequenceFlag(flag.Property):
                break;
            case IPropertyReferenceOperation { Property: { Name: "Length", IsStatic: false,
                ContainingType.SpecialType: SpecialType.System_String }, Instance: { } text }:
                if (!CoreLibrary.NonNullString(text))
                    Report(PurityAnalyzer.MayThrow, op.Syntax.GetLocation(), "string.Length (exclude null)");
                break;
            case IPropertyReferenceOperation { Property: { IsIndexer: false, GetMethod: { } getter } property } access:
                CheckNull(access, access.Instance);
                if (Ambient(property) || MutableAutoProperty(property))
                    State(op, property);
                else if (!StoredProperty(property))
                    target = getter;
                break;
            case IInvocationOperation { IsVirtual: false } call when call.TargetMethod.IsStatic ||
                call.TargetMethod.MethodKind == MethodKind.Ordinary && Row(call.TargetMethod.ContainingType):
                CheckNull(call, call.Instance);
                if (call.Syntax is InvocationExpressionSyntax invocation &&
                    compilation.GetSemanticModel(invocation.SyntaxTree).GetInterceptorMethod(invocation, token) != null)
                    Report(PurityAnalyzer.Unknown, op.Syntax.GetLocation(), "intercepted call");
                else
                {
                    var contract = CoreLibrary.Resolve(call, compilation, Stable);
                    if (!contract.Recognized && assumptions.For(call.TargetMethod) is { } external)
                    {
                        contract = external.Resolve(call, Stable);
                        if (contract.UnmetCondition == null)
                            ReportAssumption(call, external);
                    }
                    if (!contract.Recognized)
                        target = call.TargetMethod;
                    else if (contract.UnmetCondition is { } requirement)
                        Report(PurityAnalyzer.Unknown, op.Syntax.GetLocation(), requirement);
                    else if (contract.ExceptionRisk is { } riskAtCall)
                        Report(PurityAnalyzer.MayThrow, op.Syntax.GetLocation(), riskAtCall);
                }
                break;
            // An omitted argument is a value from metadata. Inspect the bound
            // constant without treating the compiler's enum conversion as user code.
            case IArgumentOperation { ArgumentKind: ArgumentKind.DefaultValue, IsImplicit: true,
                Parameter.RefKind: RefKind.None, Value.ConstantValue.HasValue: true } optional
                when Scalar(optional.Parameter.Type):
                return false;
            case IArgumentOperation { ArgumentKind: ArgumentKind.Explicit, Parameter.RefKind: RefKind.None,
                    InConversion.IsUserDefined: false, OutConversion.IsUserDefined: false }:
                break;
            case IUnaryOperation { OperatorMethod: null, IsLifted: false } unary when Scalar(op.Type):
                if (unary.IsChecked && unary.OperatorKind == UnaryOperatorKind.Minus && !op.ConstantValue.HasValue)
                    Report(PurityAnalyzer.MayThrow, op.Syntax.GetLocation(), "checked negation");
                break;
            case IBinaryOperation { OperatorMethod: null, OperatorKind: BinaryOperatorKind.Add,
                Type.SpecialType: SpecialType.System_String } concat:
                if (concat.LeftOperand.Type?.SpecialType != SpecialType.System_String ||
                    concat.RightOperand.Type?.SpecialType != SpecialType.System_String)
                    Report(PurityAnalyzer.Unknown, op.Syntax.GetLocation(), "implicit object formatting");
                break;
            case IBinaryOperation { OperatorMethod: null, IsLifted: false } binary when Scalar(op.Type):
                if (Arithmetic.Risk(binary) is { } risk)
                    Report(PurityAnalyzer.MayThrow, op.Syntax.GetLocation(), risk);
                break;
            case IConversionOperation { OperatorMethod: null, Conversion.IsUserDefined: false } cast
                when Scalar(cast.Operand.Type) && Scalar(op.Type):
                if (Arithmetic.Risk(cast))
                    Report(PurityAnalyzer.MayThrow, op.Syntax.GetLocation(), "numeric conversion");
                break;
            default:
                Report(PurityAnalyzer.Unknown, op.Syntax.GetLocation(), $"unsupported {op.Kind}");
                // These bodies are not evaluated by declaring them.
                if (op is ILocalFunctionOperation or IAnonymousFunctionOperation) return false;
                break;
        }

        return true;
    }

    // A by-value parameter can still be overwritten or aliased inside a method.
    // Compute flow only for conditionally trusted calls that depend on a guard.
    private DataFlowAnalysis? ParameterFlow(IParameterReferenceOperation reference)
    {
        var parameter = reference.Parameter;
        if (!flows.TryGetValue(parameter.ContainingSymbol, out var flow))
        {
            SyntaxNode? body = parameter.ContainingSymbol.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax(token) switch
            {
                MethodDeclarationSyntax method => (SyntaxNode?)method.Body ?? method.ExpressionBody?.Expression,
                LambdaExpressionSyntax lambda => lambda.Body,
                _ => null
            };
            if (body == null) return null;
            flow = compilation.GetSemanticModel(body.SyntaxTree).AnalyzeDataFlow(body);
            flows.Add(parameter.ContainingSymbol, flow);
        }
        return flow;
    }

    private bool Stable(IParameterReferenceOperation reference)
    {
        var flow = ParameterFlow(reference);
        var parameter = reference.Parameter;
        return flow is { Succeeded: true } &&
            !flow.WrittenInside.Contains(parameter, SymbolEqualityComparer.Default) &&
            !flow.Captured.Contains(parameter, SymbolEqualityComparer.Default);
    }

    private void ReportAssumption(IInvocationOperation call, ExternalContract contract)
    {
        var site = call.Syntax.GetLocation();
        var related = contract.Declarations;
        // Single-document analysis filters diagnostics outside the marked
        // method's span. Preserve the helper call as a related location.
        if (path.Count > 1)
        {
            related = related.Insert(0, site);
            site = root;
        }
        reportUse(Diagnostic.Create(PurityAnalyzer.Assumed, site, additionalLocations: related,
            properties: null, messageArgs: [string.Join(" -> ", path), contract.Description]));
    }

    private void ReportBoundary(IOperation operation, IMethodSymbol method)
    {
        var name = method.AssociatedSymbol?.Name ?? method.Name;
        Report(PurityAnalyzer.Effect, operation.Syntax.GetLocation(),
            $"calls [Impure] {method.ContainingType.Name}.{name}");
    }

    private void State(IOperation op, ISymbol symbol)
    {
        var action = op.Parent is IAssignmentOperation a && a.Target == op || op.Parent is IIncrementOrDecrementOperation
            ? "writes" : "reads";
        Report(PurityAnalyzer.Effect, op.Syntax.GetLocation(), $"{action} {symbol.ContainingType.Name}.{symbol.Name}");
    }

    private bool FrameworkType(INamedTypeSymbol type, string name) =>
        SymbolEqualityComparer.Default.Equals(type,
            compilation.GetSpecialType(SpecialType.System_Object).ContainingAssembly.GetTypeByMetadataName(name));

    private bool Ambient(IPropertySymbol property) => property.IsStatic && property.Name switch
    {
        "Now" or "UtcNow" => property.ContainingType.SpecialType == SpecialType.System_DateTime ||
                            FrameworkType(property.ContainingType, "System.DateTimeOffset"),
        "Today" => property.ContainingType.SpecialType == SpecialType.System_DateTime,
        "TickCount" or "TickCount64" => FrameworkType(property.ContainingType, "System.Environment"),
        _ => false
    };

    // Only these framework constructors with constant string arguments are modeled.
    // Inspect all other throw operands normally: even building a message may read state.
    private bool KnownException(IOperation? exception)
    {
        if (exception is IConversionOperation { IsImplicit: true, OperatorMethod: null } cast)
            exception = cast.Operand;
        if (exception is not IObjectCreationOperation { Initializer: null, Constructor: { } ctor } creation ||
            !creation.Arguments.All(a => a.Parameter?.Type.SpecialType == SpecialType.System_String &&
                                         a.Value.ConstantValue.HasValue)) return false;
        var type = ctor.ContainingType;
        return type.Name is "Exception" or "InvalidOperationException" or "ArgumentException" or
            "ArgumentNullException" or "ArgumentOutOfRangeException" or "OverflowException" or
            "DivideByZeroException" && FrameworkType(type, "System." + type.Name);
    }

    private bool MutableAutoProperty(IPropertySymbol property) =>
        property.IsStatic && property.SetMethod != null &&
        property.DeclaringSyntaxReferences is { Length: 1 } sources &&
        sources[0].GetSyntax(token) is PropertyDeclarationSyntax { AccessorList: { } list } &&
        list.Accessors.All(a => a.Body == null && a.ExpressionBody == null);
}
