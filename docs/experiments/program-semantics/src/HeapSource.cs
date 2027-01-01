using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace Immutive.SemanticsAnalysis;

internal sealed partial class Source
{
    internal bool Declares(string name) => compilation.Assembly.GetTypeByMetadataName(name) != null;

    // Compare the requested spelling before lowering. An unrelated overload
    // with an unsupported body or initializer must not poison this selection.
    // Assembly identity and the complete field model are checked by lowering.
    private static bool MatchesHeap(IMethodSymbol method, string[] parameters, bool instance)
    {
        if (method.IsStatic == instance || method.IsGenericMethod || method.IsVararg ||
            method.Parameters.Length != parameters.Length) return false;
        for (int i = 0; i < parameters.Length; i++)
        {
            var p = method.Parameters[i];
            string? name = p.Type switch
            {
                { SpecialType: SpecialType.System_Int32 } when p.RefKind == RefKind.Ref => "ref int",
                _ when p.RefKind != RefKind.None => null,
                { SpecialType: SpecialType.System_Int32 } => "int",
                { SpecialType: SpecialType.System_String } => "string",
                IArrayTypeSymbol { IsSZArray: true, ElementType.SpecialType: SpecialType.System_Int32 } => "int[]",
                INamedTypeSymbol { ContainingType: null, IsGenericType: false } t => HeapTypeName(t) switch
                {
                    var n when HeapKey.Reserved(n) => null,
                    var type => type
                },
                _ => null
            };
            if (name != parameters[i]) return false;
        }
        return true;
    }

    private static string HeapTypeName(INamedTypeSymbol type) =>
        type.ContainingNamespace.IsGlobalNamespace ? type.MetadataName :
            type.ContainingNamespace.ToDisplayString(NamespaceFormat) + "." + type.MetadataName;

    internal HeapBody? ResolveHeap(string key, string? implementation, CancellationToken token, Action<int> charge)
    {
        var (owner, name, parameters, instance) = HeapKey.Parse(key);
        Validate(token);
        if (compilation.Assembly.GetTypeByMetadataName(owner) is not { } type) return null;
        var members = type.GetMembers(name);
        charge(members.Length);
        foreach (var candidate in members.OfType<IMethodSymbol>())
            charge(candidate.Parameters.Length);
        if (parameters != null)
            members = [.. members.OfType<IMethodSymbol>().Where(m => MatchesHeap(m, parameters, instance))];
        if (members is not [IMethodSymbol method] || method.IsStatic == instance ||
            method.DeclaringSyntaxReferences is not [var reference])
            throw new Unsupported($"{key}: expected a unique method with a body");

        var syntax = reference.GetSyntax(token);
        var operation = compilation.GetSemanticModel(syntax.SyntaxTree).GetOperation(syntax, token);
        // A property's expression body is the getter's own implicit block.
        // A get accessor (including get => ...) instead has a method body.
        var block = (syntax, operation) switch
        {
            (MethodDeclarationSyntax or AccessorDeclarationSyntax, IMethodBodyOperation root) =>
                root.BlockBody ?? root.ExpressionBody,
            (ArrowExpressionClauseSyntax, IBlockOperation body) when method.MethodKind == MethodKind.PropertyGet => body,
            _ => null
        };
        if (block == null && !HeapLowering.IsAutoGetter(method, syntax))
            throw new Unsupported($"{key}: expected a unique method with a body");
        var lower = new HeapLowering(compilation, implementation, token, method, charge);
        var signature = lower.Signature(method);
        key = HeapKey.Format(signature.Name!, signature.Parameters!, instance);
        if (block != null) lower.Emit(block);
        else lower.EmitAutoGetter(syntax, signature);
        if (method.ReturnsVoid) lower.Code.Add(new(HeapOp.Return, key));
        return new HeapBody(key, "", signature.Parameters!, signature.Type!, lower.Slots, [.. lower.Code],
            ExternalTypes: lower.ExternalTypes.Count == 0 ? null : [.. lower.ExternalTypes.Order(StringComparer.Ordinal)],
            Instance: instance, Classes: lower.Classes);
    }

    private sealed class HeapLowering(CSharpCompilation compilation, string? implementation, CancellationToken token,
        IMethodSymbol method, Action<int> charge)
    {
        private readonly Dictionary<ILocalSymbol, int> locals = new(SymbolEqualityComparer.Default);
        private readonly Dictionary<IMethodSymbol, HeapInstruction> constructors = new(SymbolEqualityComparer.Default);
        internal List<HeapInstruction> Code { get; } = [];
        internal HashSet<string> ExternalTypes { get; } = new(StringComparer.Ordinal);
        private readonly Dictionary<string, HeapClass> classes = new(StringComparer.Ordinal);
        internal HeapClass[]? Classes => classes.Count == 0 ? null : [.. classes.Values.OrderBy(c => c.Name, StringComparer.Ordinal)];
        internal int Slots { get; private set; }
        private int depth;

        private bool IsLocal(ISymbol symbol) =>
            SymbolEqualityComparer.Default.Equals(symbol.ContainingAssembly, compilation.Assembly);

        private string Class(INamedTypeSymbol type)
        {
            string name = CheckClass(type);
            if (type.IsStatic || !type.IsAbstract && type.BaseType?.SpecialType == SpecialType.System_Object ||
                classes.ContainsKey(name))
                return name;

            // Only follow local class edges. An implementation image with a
            // matching assembly identity can have a different base chain.
            // Count the whole chain even when an ancestor is already known.
            string current = name;
            for (int level = 0; ; level++)
            {
                charge(1);
                if (level >= 64 || !IsLocal(type))
                    throw new Unsupported($"{type}: unsupported base class chain");
                var parent = type.BaseType!;
                string? next = parent.SpecialType == SpecialType.System_Object ? null : CheckClass(parent);
                classes.TryAdd(current, new(current, next, type.IsAbstract));
                if (next == null) break;
                current = next;
                type = parent;
            }
            return name;
        }

        private string CheckClass(INamedTypeSymbol type)
        {
            if (type is not { TypeKind: TypeKind.Class, IsGenericType: false, ContainingType: null,
                IsFileLocal: false, IsComImport: false, BaseType: not null } ||
                type.IsRecord || type.GetAttributes().Any(a => a.AttributeClass?.Name == "StructLayoutAttribute") ||
                !type.StaticConstructors.IsEmpty ||
                type.GetMembers().Any(m => m is IMethodSymbol { MethodKind: MethodKind.Destructor } or
                    IFieldSymbol { IsConst: true, Type.SpecialType: SpecialType.System_Decimal }))
                throw new Unsupported($"{type}: unsupported heap class or initializer");
            string name = HeapTypeName(type);
            if (HeapKey.Reserved(name) || type.SpecialType == SpecialType.System_String || !IsLocal(type) &&
                (type.ContainingAssembly.Identity.GetDisplayName() != implementation ||
                 compilation.Assembly.GetTypeByMetadataName(name) != null))
                throw new Unsupported($"{type}: ambiguous or missing class implementation");
            // A static owner is checked by its linked call. Reference types in
            // signatures and local storage require their own image check.
            if (!IsLocal(type) && !type.IsStatic) ExternalTypes.Add(name);
            return name;
        }

        private string TypeOf(ITypeSymbol type) => type switch
        {
            { SpecialType: SpecialType.System_Int32 } => "int",
            { SpecialType: SpecialType.System_String } => "string",
            IArrayTypeSymbol { IsSZArray: true, ElementType.SpecialType: SpecialType.System_Int32 } => "int[]",
            INamedTypeSymbol t => Class(t),
            _ => throw new Unsupported($"{type}: unsupported heap type")
        };

        // Only the terminal result can carry an opaque scalar. Parameters,
        // addresses and locals still need their ordinary value semantics.
        private string ReadType(ITypeSymbol type) =>
            type.SpecialType == SpecialType.System_Double ? "double" : TypeOf(type);

        internal HeapInstruction Signature(IMethodSymbol m)
        {
            bool getter = m.MethodKind == MethodKind.PropertyGet && IsLocal(m) &&
                m.AssociatedSymbol is IPropertySymbol { IsStatic: false, IsIndexer: false,
                    Parameters.IsEmpty: true, ExplicitInterfaceImplementations.IsEmpty: true };
            if (m.MethodKind != MethodKind.Ordinary && !getter || m.IsGenericMethod || m.IsVararg || m.IsVirtual || m.IsOverride ||
                m.IsAsync || m.IsAbstract || m.IsExtern || m.IsExtensionMethod || m.RefKind != RefKind.None ||
                !m.IsStatic && !IsLocal(m) && (m.DeclaredAccessibility != Accessibility.Public ||
                    m.ContainingType.DeclaredAccessibility != Accessibility.Public) ||
                m.IsPartialDefinition || m.PartialDefinitionPart != null || m.PartialImplementationPart != null ||
                m.GetAttributes().Any(a => a.AttributeClass?.Name is "MethodImplAttribute" or
                    "UnmanagedCallersOnlyAttribute" or "ConditionalAttribute" or "SpecialNameAttribute") ||
                m.Parameters.Any(p => p.IsParams || p.RefKind != RefKind.None &&
                    (p.RefKind != RefKind.Ref || p.Type.SpecialType != SpecialType.System_Int32)))
                throw new Unsupported($"{m}: expected ordinary nonvirtual method");
            string owner = Class(m.ContainingType);
            var parameters = m.Parameters.Select(p => p.RefKind == RefKind.Ref ? "ref int" : TypeOf(p.Type));
            bool booleanSlot = getter && m.ReturnType.SpecialType == SpecialType.System_Boolean &&
                m.DeclaringSyntaxReferences is [var syntax] && IsAutoGetter(m, syntax.GetSyntax(token));
            return new(HeapOp.Call, "", Name: owner + "." + m.MetadataName,
                Type: m.ReturnsVoid ? "void" : booleanSlot ? "<bool>" : ReadType(m.ReturnType),
                Assembly: IsLocal(m) ? null : m.ContainingAssembly.Identity.GetDisplayName(),
                Parameters: m.IsStatic ? [.. parameters] : [owner, .. parameters],
                Dispatch: m.IsStatic ? HeapDispatch.Static : HeapDispatch.Checked);
        }

        // A C# 14 accessor may use 'field' in its own body. Associated
        // storage alone is insufficient, as is a partial declaration.
        internal static bool IsAutoGetter(IMethodSymbol getter, SyntaxNode syntax) =>
            getter is { MethodKind: MethodKind.PropertyGet, AssociatedSymbol: IPropertySymbol
                { PartialDefinitionPart: null, PartialImplementationPart: null, IsPartialDefinition: false } } &&
            syntax is AccessorDeclarationSyntax { Body: null, ExpressionBody: null,
                SemicolonToken.IsMissing: false, Parent.Parent: PropertyDeclarationSyntax property } accessor &&
            accessor.IsKind(SyntaxKind.GetAccessorDeclaration) && accessor.SemicolonToken.IsKind(SyntaxKind.SemicolonToken) &&
            !property.Modifiers.Any(SyntaxKind.PartialKeyword);

        internal void EmitAutoGetter(SyntaxNode syntax, HeapInstruction signature)
        {
            var property = (IPropertySymbol)method.AssociatedSymbol!;
            var members = method.ContainingType.GetMembers();
            charge(members.Length);
            var fields = members.OfType<IFieldSymbol>().Where(f =>
                SymbolEqualityComparer.Default.Equals(f.AssociatedSymbol, property)).ToArray();
            if (fields is not [var field] || !field.IsImplicitlyDeclared || field.IsStatic || field.IsVolatile ||
                field.IsFixedSizeBuffer || !field.GetAttributes().IsEmpty ||
                !SymbolEqualityComparer.Default.Equals(method, property.GetMethod) ||
                !SymbolEqualityComparer.Default.Equals(method.ReturnType, field.Type))
                throw new Unsupported($"{method}: expected one ordinary automatic property field");

            // The source location is the accessor. Roslyn supplies the name
            // used to identify the storage in this particular compilation.
            var site = Site(syntax);
            Code.Add(new(HeapOp.Argument, site, 0));
            Code.Add(new(HeapOp.Field, site, Name: signature.Parameters![0] + "." + field.MetadataName,
                Type: signature.Type));
            Code.Add(new(HeapOp.Return, site));
        }

        private static string Site(IOperation node) => Site(node.Syntax);
        private static string Site(SyntaxNode syntax)
        {
            var span = syntax.GetLocation().GetLineSpan();
            return $"{span.Path}({span.StartLinePosition.Line + 1},{span.StartLinePosition.Character + 1})";
        }

        private HeapInstruction Constructor(IMethodSymbol ctor, string site)
        {
            if (constructors.TryGetValue(ctor, out var known)) return known with { Site = site };
            var type = ctor.ContainingType;
            string name = Class(type);
            Unsupported Reject() => new($"{site}: unsupported constructor on {name}");
            // Initializers also run on an implicit constructor. Reject hidden
            // storage, primary constructors and nontrivial base/delegating calls.
            if (type.BaseType?.SpecialType != SpecialType.System_Object ||
                ctor.MethodKind != MethodKind.Constructor || ctor.IsVararg || ctor.IsExtern ||
                ctor.Parameters.Any(p => p.RefKind != RefKind.None || p.IsParams) ||
                !ctor.GetAttributes().IsEmpty || type.GetMembers().Any(m =>
                    !m.IsStatic && m is IPropertySymbol or IEventSymbol ||
                    m is IFieldSymbol { IsStatic: false } field && (field.IsImplicitlyDeclared ||
                    field.DeclaringSyntaxReferences.Any(r => r.GetSyntax(token) is not
                        VariableDeclaratorSyntax { Initializer: null })))) throw Reject();
            string[] parameters = [.. ctor.Parameters.Select(p => TypeOf(p.Type))];
            var copies = new List<HeapInitialization>();
            if (ctor.IsImplicitlyDeclared)
            {
                if (parameters.Length != 0) throw Reject();
            }
            else
            {
                if (ctor.DeclaringSyntaxReferences is not [var reference] ||
                    reference.GetSyntax(token) is not ConstructorDeclarationSyntax syntax ||
                    compilation.GetSemanticModel(syntax.SyntaxTree).GetOperation(syntax, token)
                        is not IConstructorBodyOperation body ||
                    body.Initializer is not IExpressionStatementOperation
                    {
                        Operation: IInvocationOperation { TargetMethod: { MethodKind: MethodKind.Constructor,
                            ContainingType.SpecialType: SpecialType.System_Object }, Arguments.Length: 0 }
                    } || (body.BlockBody ?? body.ExpressionBody) is not { } block)
                    throw Reject();
                foreach (var statement in block.Operations)
                {
                    token.ThrowIfCancellationRequested();
                    if (statement is not IExpressionStatementOperation
                            { Operation: ISimpleAssignmentOperation { IsRef: false } assignment } ||
                        assignment.Target is not IFieldReferenceOperation target ||
                        target.Instance is not IInstanceReferenceOperation
                            { ReferenceKind: InstanceReferenceKind.ContainingTypeInstance } ||
                        assignment.Value is not IParameterReferenceOperation { Parameter: var parameter })
                        throw Reject();
                    var field = target.Field;
                    if (field.IsStatic || field.IsVolatile || field.IsFixedSizeBuffer ||
                        !SymbolEqualityComparer.Default.Equals(field.ContainingType, type) ||
                        !SymbolEqualityComparer.Default.Equals(parameter.ContainingSymbol, ctor) ||
                        !field.GetAttributes().IsEmpty || TypeOf(field.Type) != parameters[parameter.Ordinal])
                        throw Reject();
                    copies.Add(new(parameter.Ordinal, field.MetadataName, parameters[parameter.Ordinal], Site(assignment)));
                }
            }
            return constructors[ctor] = new(HeapOp.InitializeObject, site, Type: name,
                Parameters: parameters, Initializations: [.. copies]);
        }

        internal void Emit(IOperation node, bool address = false)
        {
            token.ThrowIfCancellationRequested();
            if (++depth > 200) throw new Unsupported("Source nesting limit");
            Lower(node, address);
            depth--;
        }

        private void Lower(IOperation node, bool address)
        {
            string site = Site(node);
            Unsupported Reject() => new($"{site}: unsupported heap operation {node.Kind}");
            void Add(HeapOp op, int index = 0) => Code.Add(new(op, site, index));
            if (address && node is not (IFieldReferenceOperation or IArrayElementReferenceOperation
                or IParameterReferenceOperation or ILocalReferenceOperation)) throw Reject();
            switch (node)
            {
                case IBlockOperation block:
                    foreach (var child in block.Operations) Emit(child);
                    break;
                case IWhileLoopOperation { ConditionIsTop: true, ConditionIsUntil: false,
                    Condition: { } condition } loop:
                    Loop(condition, loop.Body, []);
                    break;
                case IForLoopOperation counted:
                    foreach (var start in counted.Before) Emit(start);
                    Loop(counted.Condition, counted.Body, counted.AtLoopBottom);
                    break;
                case IConditionalOperation branch when branch.Type == null:
                    Emit(branch.Condition);
                    int skip = Code.Count;
                    Add(HeapOp.BranchFalse);
                    Emit(branch.WhenTrue);
                    if (branch.WhenFalse == null)
                        Code[skip] = Code[skip] with { Index = Code.Count };
                    else
                    {
                        int done = Code.Count;
                        Add(HeapOp.Branch);
                        Code[skip] = Code[skip] with { Index = Code.Count };
                        Emit(branch.WhenFalse);
                        Code[done] = Code[done] with { Index = Code.Count };
                    }
                    break;
                case IReturnOperation ret:
                    if (ret.ReturnedValue != null) Emit(ret.ReturnedValue);
                    Add(HeapOp.Return);
                    break;
                case IExpressionStatementOperation { Operation: ISimpleAssignmentOperation assignment }:
                    Emit(assignment);
                    break;
                case IExpressionStatementOperation { Operation: IIncrementOrDecrementOperation
                    { OperatorMethod: null, IsLifted: false, Type.SpecialType: SpecialType.System_Int32,
                      Target: ILocalReferenceOperation { Local: { RefKind: RefKind.None,
                          Type.SpecialType: SpecialType.System_Int32 } counter } } step }
                    when locals.TryGetValue(counter, out int counterSlot):
                    // Only the discarded form. A checked fault precedes the slot update.
                    Add(HeapOp.Local, counterSlot);
                    Add(HeapOp.Constant, 1);
                    Add(step.Kind == OperationKind.Increment
                        ? step.IsChecked ? HeapOp.AddChecked : HeapOp.Add
                        : step.IsChecked ? HeapOp.SubChecked : HeapOp.Sub);
                    Add(HeapOp.StoreLocal, counterSlot);
                    break;
                case IExpressionStatementOperation { Operation: IInvocationOperation invocation }:
                    Emit(invocation);
                    if (!invocation.TargetMethod.ReturnsVoid) Add(HeapOp.Pop);
                    break;
                case IVariableDeclarationGroupOperation group:
                    foreach (var declaration in group.Declarations)
                    foreach (var variable in declaration.Declarators)
                    {
                        var symbol = variable.Symbol;
                        if (symbol.RefKind != RefKind.None && (symbol.RefKind != RefKind.Ref ||
                            symbol.Type.SpecialType != SpecialType.System_Int32)) throw Reject();
                        TypeOf(symbol.Type);
                        int index = Slots++;
                        locals.Add(symbol, index);
                        if (variable.Initializer is { } init)
                        {
                            Emit(init.Value, symbol.RefKind == RefKind.Ref);
                            Add(HeapOp.StoreLocal, index);
                        }
                    }
                    break;
                case ISimpleAssignmentOperation a when !a.IsRef && a.Parent is IExpressionStatementOperation:
                    // The C# reading in #626 checks the destination before the RHS.
                    Emit(a.Target, true);
                    Emit(a.Value);
                    Add(HeapOp.Write);
                    break;
                case ILocalReferenceOperation local when locals.TryGetValue(local.Local, out int slot):
                    Variable(HeapOp.Local, HeapOp.LocalAddress, slot, local.Local.RefKind);
                    break;
                case IInstanceReferenceOperation { ReferenceKind: InstanceReferenceKind.ContainingTypeInstance } self
                    when !method.IsStatic && SymbolEqualityComparer.Default.Equals(self.Type,
                        self.Syntax is BaseExpressionSyntax ? method.ContainingType.BaseType : method.ContainingType):
                    Add(HeapOp.Argument, 0);
                    break;
                // Captured primary-constructor parameters live in hidden fields.
                case IParameterReferenceOperation p
                    when SymbolEqualityComparer.Default.Equals(p.Parameter.ContainingSymbol, method):
                    Variable(HeapOp.Argument, HeapOp.ArgumentAddress, p.Parameter.Ordinal + (method.IsStatic ? 0 : 1),
                        p.Parameter.RefKind);
                    break;
                case ILiteralOperation { ConstantValue: { HasValue: true, Value: null } }:
                    Add(HeapOp.Null);
                    break;
                case IDefaultValueOperation { Type.IsReferenceType: true }:
                    Add(HeapOp.Null);
                    break;
                case IConversionOperation c when c.OperatorMethod == null &&
                    (c.Conversion.IsIdentity || c.Conversion.IsReference && c.IsImplicit &&
                        (c.Type?.SpecialType == SpecialType.System_Object && c.Parent is IBinaryOperation ||
                         c.Type is INamedTypeSymbol targetType && Upcast(c.Operand.Type, targetType)) ||
                     c.Operand is ILiteralOperation { ConstantValue.Value: null }
                        && c.Type?.IsReferenceType == true):
                    Emit(c.Operand);
                    break;
                case IFieldReferenceOperation f when IsLocal(f.Field) && !f.Field.IsVolatile && !f.Field.IsConst &&
                    !f.Field.IsImplicitlyDeclared && !f.Field.IsFixedSizeBuffer && f.Field.GetAttributes().IsEmpty:
                    if (f.Instance != null) Emit(f.Instance);
                    var op = f.Field.IsStatic ? address ? HeapOp.StaticAddress : HeapOp.Static :
                        address ? HeapOp.FieldAddress : HeapOp.Field;
                    Code.Add(new(op, site, Name: Class(f.Field.ContainingType) + "." + f.Field.MetadataName,
                        Type: op == HeapOp.Field ? ReadType(f.Field.Type) : TypeOf(f.Field.Type)));
                    break;
                case IObjectCreationOperation { Constructor: { } ctor, Initializer: null } creation when IsLocal(ctor):
                    var allocation = Constructor(ctor, site);
                    // C# §12.8.17.2.1 allocates and zeroes the receiver before
                    // §12.6.6 evaluates the invocation's arguments. The receiver
                    // remains below them even through nested constructions.
                    Code.Add(new(HeapOp.ReserveObject, site, Type: allocation.Type));
                    Arguments(creation.Arguments);
                    Code.Add(allocation);
                    break;
                case IArrayCreationOperation { DimensionSizes: [var length] } array
                    when TypeOf(array.Type!) == "int[]" && length.Type?.SpecialType == SpecialType.System_Int32:
                    Emit(length);
                    Add(HeapOp.NewArray);
                    if (array.Initializer is { ElementValues: var elements })
                    {
                        // Roslyn supplies a constant length even for new[] { ... }.
                        // Retain the fresh array below each pending element assignment.
                        if (length.ConstantValue is not { HasValue: true, Value: int size } || size != elements.Length ||
                            length is IConversionOperation { Conversion.IsIdentity: false }) throw Reject();
                        for (int i = 0; i < elements.Length; i++)
                        {
                            var item = elements[i];
                            if (item.Type?.SpecialType != SpecialType.System_Int32 ||
                                item is IConversionOperation { Conversion.IsIdentity: false }) throw Reject();
                            Add(HeapOp.Dup);
                            Add(HeapOp.Constant, i);
                            Add(HeapOp.ElementAddress);
                            Emit(item);
                            Code.Add(new(HeapOp.Write, Site(item)));
                        }
                    }
                    break;
                case IArrayElementReferenceOperation { Indices: [var index] } element
                    when TypeOf(element.ArrayReference.Type!) == "int[]" && index.Type?.SpecialType == SpecialType.System_Int32:
                    Emit(element.ArrayReference);
                    Emit(index);
                    Add(address ? HeapOp.ElementAddress : HeapOp.Element);
                    break;
                case IPropertyReferenceOperation { Property.Name: "Length", Instance: { Type: IArrayTypeSymbol } instance }
                    when TypeOf(instance.Type) == "int[]":
                    Emit(instance);
                    Add(HeapOp.Length);
                    break;
                case IPropertyReferenceOperation { Property.GetMethod: { } getter, Arguments.IsEmpty: true,
                    Instance: { } owner } when IsLocal(getter):
                    var read = Signature(getter);
                    Emit(owner);
                    Code.Add(read with { Site = site });
                    break;
                case IUnaryOperation { OperatorMethod: null, IsLifted: false, OperatorKind: UnaryOperatorKind.BitwiseNegation,
                    Type.SpecialType: SpecialType.System_Int32 } complement:
                    Emit(complement.Operand);
                    Add(HeapOp.Not);
                    break;
                case IBinaryOperation { OperatorMethod: null, IsLifted: false,
                    LeftOperand.Type.SpecialType: SpecialType.System_Int32, RightOperand.Type.SpecialType: SpecialType.System_Int32,
                    OperatorKind: BinaryOperatorKind.LessThan or BinaryOperatorKind.GreaterThan or
                        BinaryOperatorKind.LessThanOrEqual or BinaryOperatorKind.GreaterThanOrEqual } comparison:
                    Emit(comparison.LeftOperand);
                    Emit(comparison.RightOperand);
                    Add(comparison.OperatorKind is BinaryOperatorKind.LessThan or BinaryOperatorKind.GreaterThanOrEqual
                        ? HeapOp.Less : HeapOp.Greater);
                    if (comparison.OperatorKind is BinaryOperatorKind.LessThanOrEqual or BinaryOperatorKind.GreaterThanOrEqual)
                    {
                        Add(HeapOp.Constant, 0);
                        Add(HeapOp.Equal);
                    }
                    break;
                case IBinaryOperation { OperatorMethod: null, IsLifted: false,
                    OperatorKind: BinaryOperatorKind.Equals or BinaryOperatorKind.NotEquals } test
                    when test.Type?.SpecialType == SpecialType.System_Boolean:
                    // Roslyn also represents predefined string value equality
                    // with no OperatorMethod. Only comparison with null is
                    // determined by identity. Still evaluate both operands.
                    if ((test.LeftOperand.Type?.SpecialType == SpecialType.System_String ||
                         test.RightOperand.Type?.SpecialType == SpecialType.System_String) &&
                        test.LeftOperand.ConstantValue is not { HasValue: true, Value: null } &&
                        test.RightOperand.ConstantValue is not { HasValue: true, Value: null })
                        throw new Unsupported($"{site}: string equality requires contents");
                    Emit(test.LeftOperand);
                    Emit(test.RightOperand);
                    Add(HeapOp.Equal);
                    if (test.OperatorKind == BinaryOperatorKind.NotEquals)
                    {
                        Add(HeapOp.Constant, 0);
                        Add(HeapOp.Equal);
                    }
                    break;
                case IBinaryOperation b when b.Type?.SpecialType == SpecialType.System_Int32 &&
                    b.OperatorMethod == null && !b.IsLifted:
                    Emit(b.LeftOperand);
                    Emit(b.RightOperand);
                    Add(b.OperatorKind switch
                    {
                        BinaryOperatorKind.Add => b.IsChecked ? HeapOp.AddChecked : HeapOp.Add,
                        BinaryOperatorKind.Subtract => b.IsChecked ? HeapOp.SubChecked : HeapOp.Sub,
                        BinaryOperatorKind.RightShift => HeapOp.ShrMasked,
                        _ => throw Reject()
                    });
                    break;
                case IInvocationOperation call when !call.IsVirtual && call.TargetMethod.IsStatic == (call.Instance == null):
                    var target = Signature(call.TargetMethod);
                    if (call.Instance is { } receiver)
                    {
                        if (!SymbolEqualityComparer.Default.Equals(receiver.Type, call.TargetMethod.ContainingType) &&
                            !Upcast(receiver.Type, call.TargetMethod.ContainingType))
                            throw Reject();
                        // Save the receiver before evaluating arguments. Check for null only at Call.
                        Emit(receiver);
                    }
                    Arguments(call.Arguments);
                    Code.Add(target with { Site = site });
                    break;
                case { ConstantValue: { HasValue: true, Value: int value }, Type.SpecialType: SpecialType.System_Int32 }:
                    Add(HeapOp.Constant, value);
                    break;
                case IEmptyOperation: break;
                default: throw Reject();
            }

            bool Upcast(ITypeSymbol? from, INamedTypeSymbol to)
            {
                if (from is not INamedTypeSymbol actual || !IsLocal(actual) || !IsLocal(to) ||
                    compilation.ClassifyConversion(actual, to) is not { IsReference: true, IsImplicit: true }) return false;
                Class(actual);
                Class(to);
                return true;
            }

            // Before runs once. Normal fall-through from the body runs the
            // iterators before retesting. Branch statements remain unsupported.
            void Loop(IOperation? test, IOperation body, ImmutableArray<IOperation> bottom)
            {
                int head = Code.Count;
                if (test != null) Emit(test);
                int exit = Code.Count;
                if (test != null) Add(HeapOp.BranchFalse);
                Emit(body);
                foreach (var iterator in bottom) Emit(iterator);
                Add(HeapOp.Branch, head);
                if (test != null) Code[exit] = Code[exit] with { Index = Code.Count };
            }

            // Preserve written order even for named arguments. Only then
            // supply values to a method or constructor in parameter order.
            void Arguments(ImmutableArray<IArgumentOperation> arguments)
            {
                int start = Slots;
                Slots += arguments.Length;
                foreach (var arg in arguments)
                {
                    if (arg.ArgumentKind != ArgumentKind.Explicit || arg.Parameter == null) throw Reject();
                    Emit(arg.Value, arg.Parameter.RefKind == RefKind.Ref);
                    Add(HeapOp.StoreLocal, start + arg.Parameter.Ordinal);
                }
                for (int i = 0; i < arguments.Length; i++) Add(HeapOp.Local, start + i);
            }

            void Variable(HeapOp load, HeapOp takeAddress, int index, RefKind kind)
            {
                Add(address && kind == RefKind.None ? takeAddress : load, index);
                if (!address && kind == RefKind.Ref) Add(HeapOp.Read);
            }
        }
    }
}
