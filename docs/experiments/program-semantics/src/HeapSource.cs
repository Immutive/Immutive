using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace Immutive.SemanticsAnalysis;

internal sealed partial class Source
{
    internal bool Declares(string name) => compilation.Assembly.GetTypeByMetadataName(name) != null;

    internal HeapBody? ResolveHeap(string key, string? implementation, CancellationToken token)
    {
        Validate(token);
        int dot = key.LastIndexOf('.');
        if (dot <= 0 || compilation.Assembly.GetTypeByMetadataName(key[..dot]) is not { } type) return null;
        if (type.GetMembers(key[(dot + 1)..]) is not [IMethodSymbol method] ||
            method.DeclaringSyntaxReferences is not [var reference] ||
            reference.GetSyntax(token) is not MethodDeclarationSyntax syntax ||
            compilation.GetSemanticModel(syntax.SyntaxTree).GetOperation(syntax, token)
                is not IMethodBodyOperation root || (root.BlockBody ?? root.ExpressionBody) is not { } block)
            throw new Unsupported($"{key}: expected a unique method with a body");

        var lower = new HeapLowering(compilation, implementation, token);
        var signature = lower.Signature(method);
        lower.Emit(block);
        if (method.ReturnsVoid) lower.Code.Add(new(HeapOp.Return, key));
        var body = new HeapBody(key, "", signature.Parameters!, signature.Type!, lower.Slots, [.. lower.Code]);
        return body with { Version = Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(body))) };
    }

    private sealed class HeapLowering(CSharpCompilation compilation, string? implementation, CancellationToken token)
    {
        private readonly Dictionary<ILocalSymbol, int> locals = new(SymbolEqualityComparer.Default);
        internal List<HeapInstruction> Code { get; } = [];
        internal int Slots { get; private set; }
        private int depth;

        private bool IsLocal(ISymbol symbol) =>
            SymbolEqualityComparer.Default.Equals(symbol.ContainingAssembly, compilation.Assembly);

        private string Class(INamedTypeSymbol type)
        {
            if (type is not { TypeKind: TypeKind.Class, IsGenericType: false, ContainingType: null,
                IsFileLocal: false, BaseType.SpecialType: SpecialType.System_Object } ||
                type.IsRecord || type.GetAttributes().Any(a => a.AttributeClass?.Name == "StructLayoutAttribute") ||
                !type.StaticConstructors.IsEmpty ||
                type.GetMembers().Any(m => m is IMethodSymbol { MethodKind: MethodKind.Destructor } or
                    IFieldSymbol { IsConst: true, Type.SpecialType: SpecialType.System_Decimal }))
                throw new Unsupported($"{type}: unsupported heap class or initializer");
            string name = type.ContainingNamespace.IsGlobalNamespace ? type.MetadataName :
                type.ContainingNamespace.ToDisplayString(NamespaceFormat) + "." + type.MetadataName;
            if (name is "int" or "void" || !IsLocal(type) &&
                (type.ContainingAssembly.Identity.GetDisplayName() != implementation ||
                 compilation.Assembly.GetTypeByMetadataName(name) != null))
                throw new Unsupported($"{type}: ambiguous or missing class implementation");
            return name;
        }

        private string TypeOf(ITypeSymbol type) => type switch
        {
            { SpecialType: SpecialType.System_Int32 } => "int",
            IArrayTypeSymbol { IsSZArray: true, ElementType.SpecialType: SpecialType.System_Int32 } => "int[]",
            INamedTypeSymbol t => Class(t),
            _ => throw new Unsupported($"{type}: unsupported heap type")
        };

        internal HeapInstruction Signature(IMethodSymbol m)
        {
            if (!m.IsStatic || m.MethodKind != MethodKind.Ordinary || m.IsGenericMethod || m.IsVararg ||
                m.IsAsync || m.IsAbstract || m.IsExtern || m.IsExtensionMethod || m.RefKind != RefKind.None ||
                m.IsPartialDefinition || m.PartialDefinitionPart != null || m.PartialImplementationPart != null ||
                m.GetAttributes().Any(a => a.AttributeClass?.Name is "MethodImplAttribute" or
                    "UnmanagedCallersOnlyAttribute" or "ConditionalAttribute") ||
                m.Parameters.Any(p => p.IsParams || p.RefKind != RefKind.None &&
                    (p.RefKind != RefKind.Ref || p.Type.SpecialType != SpecialType.System_Int32)))
                throw new Unsupported($"{m}: expected ordinary static method");
            return new(HeapOp.Call, "", Name: Class(m.ContainingType) + "." + m.MetadataName,
                Type: m.ReturnsVoid ? "void" : TypeOf(m.ReturnType),
                Assembly: IsLocal(m) ? null : m.ContainingAssembly.Identity.GetDisplayName(),
                Parameters: [.. m.Parameters.Select(p => p.RefKind == RefKind.Ref ? "ref int" : TypeOf(p.Type))]);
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
            var span = node.Syntax.GetLocation().GetLineSpan();
            string site = $"{span.Path}({span.StartLinePosition.Line + 1},{span.StartLinePosition.Character + 1})";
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
                    int head = Code.Count;
                    Emit(condition);
                    int exit = Code.Count;
                    Add(HeapOp.BranchFalse);
                    Emit(loop.Body);
                    Add(HeapOp.Branch, head);
                    Code[exit] = Code[exit] with { Index = Code.Count };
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
                case IParameterReferenceOperation p:
                    Variable(HeapOp.Argument, HeapOp.ArgumentAddress, p.Parameter.Ordinal, p.Parameter.RefKind);
                    break;
                case ILiteralOperation { ConstantValue: { HasValue: true, Value: null } }:
                    Add(HeapOp.Null);
                    break;
                case IDefaultValueOperation { Type.IsReferenceType: true }:
                    Add(HeapOp.Null);
                    break;
                case IConversionOperation c when c.OperatorMethod == null &&
                    (c.Conversion.IsIdentity || c.Conversion.IsReference && c.IsImplicit &&
                        c.Type?.SpecialType == SpecialType.System_Object && c.Parent is IBinaryOperation ||
                     c.Operand is ILiteralOperation { ConstantValue.Value: null }
                        && c.Type?.IsReferenceType == true):
                    Emit(c.Operand);
                    break;
                case IFieldReferenceOperation f when IsLocal(f.Field) && !f.Field.IsVolatile && !f.Field.IsConst &&
                    !f.Field.IsFixedSizeBuffer && f.Field.GetAttributes().IsEmpty:
                    if (f.Instance != null) Emit(f.Instance);
                    var op = f.Field.IsStatic ? address ? HeapOp.StaticAddress : HeapOp.Static :
                        address ? HeapOp.FieldAddress : HeapOp.Field;
                    Code.Add(new(op, site, Name: Class(f.Field.ContainingType) + "." + f.Field.MetadataName,
                        Type: TypeOf(f.Field.Type)));
                    break;
                case IObjectCreationOperation { Constructor: { IsImplicitlyDeclared: true } ctor,
                    Arguments.Length: 0, Initializer: null } when IsLocal(ctor):
                    var type = ctor.ContainingType;
                    // An implicit constructor can still execute user initializers.
                    if (type.GetMembers().Any(m => !m.IsStatic && m is IPropertySymbol or IEventSymbol ||
                        m is IFieldSymbol { IsStatic: false } field && (field.IsImplicitlyDeclared ||
                        field.DeclaringSyntaxReferences.Any(r => r.GetSyntax(token) is not
                            VariableDeclaratorSyntax { Initializer: null })))) throw Reject();
                    Code.Add(new(HeapOp.NewObject, site, Type: Class(type)));
                    break;
                case IArrayCreationOperation { DimensionSizes: [var length], Initializer: null } array
                    when TypeOf(array.Type!) == "int[]" && length.Type?.SpecialType == SpecialType.System_Int32:
                    Emit(length);
                    Add(HeapOp.NewArray);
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
                case IInvocationOperation call when call.Instance == null && !call.IsVirtual:
                    var target = Signature(call.TargetMethod);
                    // Preserve written order even for named arguments.
                    int start = Slots;
                    Slots += call.Arguments.Length;
                    foreach (var arg in call.Arguments)
                    {
                        if (arg.ArgumentKind != ArgumentKind.Explicit || arg.Parameter == null) throw Reject();
                        Emit(arg.Value, arg.Parameter.RefKind == RefKind.Ref);
                        Add(HeapOp.StoreLocal, start + arg.Parameter.Ordinal);
                    }
                    for (int i = 0; i < call.Arguments.Length; i++) Add(HeapOp.Local, start + i);
                    Code.Add(target with { Site = site });
                    break;
                case { ConstantValue: { HasValue: true, Value: int value }, Type.SpecialType: SpecialType.System_Int32 }:
                    Add(HeapOp.Constant, value);
                    break;
                case IEmptyOperation: break;
                default: throw Reject();
            }

            void Variable(HeapOp load, HeapOp takeAddress, int index, RefKind kind)
            {
                Add(address && kind == RefKind.None ? takeAddress : load, index);
                if (!address && kind == RefKind.Ref) Add(HeapOp.Read);
            }
        }
    }
}
