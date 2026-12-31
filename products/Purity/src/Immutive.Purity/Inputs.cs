using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;
using System.Linq;
using System.Reflection;

namespace Immutive.Purity;

internal sealed partial class Inspection
{
    private SearchState<INamedTypeSymbol> rows;
    private int inputBudget = 256;

    private bool Value(ITypeSymbol? type) => Scalar(type) || FrameworkValue(type) || Row(type);
    private bool Input(ITypeSymbol? type) => Value(type) || Sequence(type) || HashCollection(type);

    // An opt-in never substitutes for a structural check. The two analyzers
    // run independently and diagnostics can be suppressed by a consumer.
    private bool Row(ITypeSymbol? type)
    {
        if (type is not INamedTypeSymbol { IsRefLikeType: false,
                TypeKind: TypeKind.Class or TypeKind.Struct } row ||
            !SymbolEqualityComparer.Default.Equals(row.ContainingAssembly, compilation.Assembly)) return false;
        if (row.IsGenericType && !GenericStorage(row)) return false;
        if (rows.TryGetValue(row, out bool known)) return known;
        if (--inputBudget < 0 || !HasStack()) return false;
        token.ThrowIfCancellationRequested();
        if (contracts.ScalarStorage is { } proof && ReferenceEquals(proof.Symbol, row) &&
            inputBudget >= proof.Cost)
        {
            inputBudget -= proof.Cost;
            return rows.Set(row, true);
        }
        int budget = inputBudget;
        rows.Set(row, false); // Cyclic models stay unverified.
        // Validate even unused type arguments. GetMembers on a constructed
        // type then exposes the actual types in all nested storage slots.
        foreach (var argument in row.TypeArguments)
            if (--inputBudget < 0 || !StorageInput(argument)) return false;
        if (contracts.Mutable(row) || !SafeTypeInitialization(row) || row.DeclaringSyntaxReferences.IsEmpty ||
            row.IsReferenceType && (!row.IsSealed || row.BaseType?.SpecialType != SpecialType.System_Object ||
                                    !contracts.Immutable(row))) return false;
        // Only scalar fields. Even a single nested value could depend on
        // the caller's generic bindings, cycle detection or initialization.
        bool simple = !row.IsGenericType && row.StaticConstructors.IsEmpty;
        foreach (var member in row.GetMembers())
        {
            token.ThrowIfCancellationRequested();
            if (member.IsStatic) continue;
            if (member is IEventSymbol or IPropertySymbol { ReturnsByRef: true } or
                IMethodSymbol { ReturnsByRef: true } or IMethodSymbol { MethodKind: MethodKind.Destructor })
                return false;
            if (member is not IFieldSymbol field) continue;
            if (--inputBudget < 0 || !field.IsReadOnly || field.RefKind != RefKind.None ||
                field.IsFixedSizeBuffer || !StorageInput(field.Type)) return false;
            simple &= Scalar(field.Type);
        }
        if (simple) contracts.ScalarStorage = new(row, budget - inputBudget);
        return rows.Set(row, true);
    }

    private bool Receiver(IMethodSymbol method) =>
        Row(method.ContainingType) && (method.ContainingType.IsReferenceType || method.IsReadOnly ||
                                      contracts.Immutable(method.ContainingType));

    private void CheckNull(IOperation access, IOperation? receiver)
    {
        // A later null risk cannot displace an existing primary diagnostic.
        if (result == null && receiver?.Type?.IsReferenceType == true &&
            receiver is not (IInstanceReferenceOperation or IObjectCreationOperation or IWithOperation) &&
            !(receiver is ILocalReferenceOperation local && StableInitializer(local.Local)?.Value is
                BaseObjectCreationExpressionSyntax or WithExpressionSyntax) &&
            !(receiver is IParameterReferenceOperation p && Guards.IsNonNull(receiver, p.Parameter)))
            Report(PurityAnalyzer.MayThrow, access.Syntax.GetLocation(), "instance access (exclude null)");
    }

    // A successful new yields a non-null receiver. A later assignment (even
    // on another branch) or capture invalidates that fact for the local.
    private EqualsValueClauseSyntax? StableInitializer(ILocalSymbol local, bool allowCapture = false)
    {
        if (local.RefKind != RefKind.None || local.DeclaringSyntaxReferences is not { Length: 1 } sources ||
            sources[0].GetSyntax(token) is not VariableDeclaratorSyntax
            {
                Initializer: { } initializer,
                Parent: VariableDeclarationSyntax { Variables.Count: 1, Parent: LocalDeclarationStatementSyntax statement }
            } || statement.Parent is not BlockSyntax block) return null;
        var flows = flowCache ??= new(SymbolEqualityComparer.Default);
        if (!flows.TryGetValue(local, out var flow))
        {
            var next = block.Statements.IndexOf(statement) + 1;
            if (next >= block.Statements.Count) return null;
            var model = Model(statement.SyntaxTree);
            flow = model.AnalyzeDataFlow(block.Statements[next], block.Statements.Last());
            flows.Add(local, flow);
        }
        return flow is { Succeeded: true } &&
            !flow.WrittenInside.Contains(local, SymbolEqualityComparer.Default) &&
            (allowCapture || !flow.Captured.Contains(local, SymbolEqualityComparer.Default)) ? initializer : null;
    }

    // A projection often reads and updates the same auto-property. Reuse
    // only its backing-field identity. Always recheck the receiver and value.
    private IPropertySymbol? lastStored;

    private bool StoredProperty(IPropertySymbol property)
    {
        if (property.IsStatic || !Row(property.ContainingType) || !Input(property.Type)) return false;
        token.ThrowIfCancellationRequested();
        if (ReferenceEquals(property, lastStored)) return true;
        if (ReferenceEquals(property, contracts.LastStorage))
        {
            lastStored = property;
            return true;
        }
        if (!AutomaticProperty(property)) return false;
        foreach (var member in property.ContainingType.GetMembers())
        {
            token.ThrowIfCancellationRequested();
            if (member is IFieldSymbol field && SymbolEqualityComparer.Default.Equals(field.AssociatedSymbol, property))
            {
                contracts.LastStorage = lastStored = property;
                return true;
            }
        }
        return false;
    }

    private bool AutomaticProperty(IPropertySymbol property)
    {
        if (property.IsStatic || property.IsIndexer || property.RefKind != RefKind.None ||
            property.PartialImplementationPart != null || property.PartialDefinitionPart != null ||
            property.GetMethod is not { IsVirtual: false, IsAbstract: false } ||
            (property.GetMethod.MethodImplementationFlags & MethodImplAttributes.Synchronized) != 0 ||
            property.DeclaringSyntaxReferences is not { Length: 1 } sources) return false;
        // Only compiler storage. A custom getter can read the clock even in
        // an immutable type, so inspect its body through the normal call path.
        var syntax = sources[0].GetSyntax(token);
        return syntax is ParameterSyntax ||
            syntax is PropertyDeclarationSyntax { AccessorList: { } list, ExpressionBody: null } &&
            list.Accessors.All(a => a.Body == null && a.ExpressionBody == null);
    }

    public Diagnostic? CheckLambda(IAnonymousFunctionOperation lambda, Location entry)
    {
        root = entry;
        path.Add(null); // Standalone lambda entry point.
        var method = lambda.Symbol;
        if ((method.MethodImplementationFlags & MethodImplAttributes.Synchronized) != 0)
            Report(PurityAnalyzer.Unknown, entry, "implicit synchronization");
        if (method.IsAsync || method.RefKind != RefKind.None || !Input(method.ReturnType) ||
            method.Parameters.Any(p => p.RefKind != RefKind.None || !Input(p.Type)))
            Report(PurityAnalyzer.Unknown, entry, "unsupported lambda signature");
        Visit(lambda.Body, method, 0);
        return Complete();
    }
}
