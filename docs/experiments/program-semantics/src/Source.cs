using System.Security.Cryptography;
using System.Runtime.InteropServices;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace Immutive.SemanticsAnalysis;

internal sealed class Source(CSharpCompilation compilation)
{
    private bool validated;
    private readonly HashSet<INamedTypeSymbol> checkedTypes = new(SymbolEqualityComparer.Default);
    private static readonly SymbolDisplayFormat NamespaceFormat = SymbolDisplayFormat.CSharpErrorMessageFormat
        .RemoveMiscellaneousOptions(SymbolDisplayMiscellaneousOptions.EscapeKeywordIdentifiers);

    private void Validate(CancellationToken token)
    {
        if (validated) return;
        if (compilation.GetDiagnostics(token).Any(d => d.Severity == DiagnosticSeverity.Error))
            throw new Unsupported("Compilation has errors");
        if (compilation.Assembly.GetAttributes().Any(a => a.AttributeClass?.Name == "ReferenceAssemblyAttribute"))
            throw new Unsupported("Reference assembly has no implementation");
        foreach (var tree in compilation.SyntaxTrees)
        {
            var root = tree.GetRoot(token);
            var model = compilation.GetSemanticModel(tree);
            foreach (var method in root.DescendantNodes().OfType<MethodDeclarationSyntax>())
            {
                token.ThrowIfCancellationRequested();
                if (method.AttributeLists.Count != 0 &&
                    model.GetDeclaredSymbol(method, token)?.GetAttributes().Any(a =>
                        a.AttributeClass?.Name is "ModuleInitializerAttribute" or "InterceptsLocationAttribute") == true)
                    throw new Unsupported("Module initializer or interceptor");
            }
        }
        validated = true;
    }

    internal Body? Resolve(string key, CancellationToken token)
    {
        Validate(token);
        int separator = key.LastIndexOf('.');
        if (separator < 1) return null;
        var type = compilation.Assembly.GetTypeByMetadataName(key[..separator]);
        if (type == null) return null;
        var selector = MethodSelector.Parse(key[(separator + 1)..]);
        var members = type.GetMembers(selector.Name);
        if (selector.Parameters != null)
            members = [.. members.OfType<IMethodSymbol>().Where(selector.Matches)];
        if (members is not [IMethodSymbol method])
            throw new Unsupported($"{key}: missing or ambiguous source method");
        Check(method);
        if (!checkedTypes.Contains(type))
        {
            // A const decimal needs runtime storage. Roslyn synthesizes its
            // initializer during emit, outside the source symbol member list.
            if (!type.StaticConstructors.IsEmpty || type.GetMembers().Any(m =>
                m is IFieldSymbol { IsConst: true, Type.SpecialType: SpecialType.System_Decimal }))
                throw new Unsupported($"{key}: type initializer");
            checkedTypes.Add(type);
        }
        if (method.DeclaringSyntaxReferences is not [var reference] ||
            reference.GetSyntax(token) is not MethodDeclarationSyntax declaration ||
            compilation.GetSemanticModel(declaration.SyntaxTree).GetOperation(declaration, token)
                is not IMethodBodyOperation root || (root.BlockBody ?? root.ExpressionBody) is not { } block)
            throw new Unsupported($"{key}: no method body");

        var lower = new Lowering(compilation, token);
        lower.Emit(block);
        bool[] refs = method.Parameters.Select(p => p.RefKind == RefKind.Ref).ToArray();
        // Include resolved bindings, checked flags, argument shapes and locations in validation.
        var code = lower.Code.ToArray();
        return new(key, Fingerprint(key, refs, lower.LocalCount, code), refs, lower.LocalCount, code);
    }

    // This is a session-local fingerprint. Frame all strings by code unit count
    // (including null vs empty) and include every field of every lowered operation.
    private static string Fingerprint(string key, bool[] refs, int locals, Instruction[] code)
    {
        using var stream = new MemoryStream();
        using var output = new BinaryWriter(stream);
        void WriteText(string? value)
        {
            output.Write(value?.Length ?? -1);
            if (value != null) output.Write(MemoryMarshal.AsBytes(value.AsSpan()));
        }
        WriteText(key);
        output.Write(refs.Length);
        foreach (bool r in refs) output.Write(r);
        output.Write(locals);
        output.Write(code.Length);
        foreach (var op in code)
        {
            output.Write((int)op.Code);
            WriteText(op.Location);
            output.Write(op.Operand);
            WriteText(op.Target);
            WriteText(op.Shape);
            WriteText(op.Assembly);
        }
        return Convert.ToHexStringLower(SHA256.HashData(stream.GetBuffer().AsSpan(0, (int)stream.Length)));
    }

    private static void Check(IMethodSymbol m)
    {
        if (!m.IsStatic || m.MethodKind != MethodKind.Ordinary || m.IsGenericMethod ||
            m.IsVararg || m.IsAsync || m.IsAbstract || m.IsVirtual || m.IsExtern || m.IsExtensionMethod ||
            m.IsPartialDefinition || m.PartialDefinitionPart != null || m.PartialImplementationPart != null ||
            m.ContainingType is not { IsGenericType: false, ContainingType: null, IsFileLocal: false } ||
            m.ReturnType.SpecialType != SpecialType.System_Int32 || m.RefKind != RefKind.None ||
            m.Parameters.Any(p => p.Type.SpecialType != SpecialType.System_Int32 ||
                p.RefKind is not (RefKind.Ref or RefKind.None) || p.IsParams) ||
            m.GetAttributes().Any(a => a.AttributeClass?.Name is
                "MethodImplAttribute" or "UnmanagedCallersOnlyAttribute" or "ConditionalAttribute") ||
            (m.MethodImplementationFlags & System.Reflection.MethodImplAttributes.Synchronized) != 0)
            throw new Unsupported($"{m}: unsupported method");
    }

    private sealed class Lowering(CSharpCompilation compilation, CancellationToken token)
    {
        private readonly Dictionary<ILocalSymbol, int> locals = new(SymbolEqualityComparer.Default);
        internal int LocalCount => locals.Count;
        internal List<Instruction> Code { get; } = [];

        private static string Location(IOperation operation)
        {
            var span = operation.Syntax.GetLocation().GetLineSpan();
            return $"{span.Path}({span.StartLinePosition.Line + 1},{span.StartLinePosition.Character + 1})";
        }

        private void Patch(int at) => Code[at] = Code[at] with { Operand = Code.Count };
        private int depth;

        internal void Emit(IOperation node, bool address = false)
        {
            token.ThrowIfCancellationRequested();
            if (++depth > 256) throw new Unsupported("Source nesting limit");
            Lower(node, address);
            depth--;
        }

        private void Lower(IOperation node, bool address)
        {
            var site = Location(node);
            void Add(Op code, int operand = 0) => Code.Add(new(code, site, operand));
            Unsupported Reject() => new($"{site}: unsupported {node.Kind}");
            if (address && node is not (IParameterReferenceOperation or ILocalReferenceOperation)) throw Reject();
            if (!address && node.ConstantValue is { HasValue: true, Value: int literal })
            {
                Add(Op.Constant, literal);
                return;
            }
            if (!address && node.ConstantValue is { HasValue: true, Value: bool flag })
            {
                Add(Op.Constant, flag ? 1 : 0);
                return;
            }
            switch (node)
            {
                case IBlockOperation block:
                    foreach (var part in block.Operations) Emit(part);
                    break;
                case IEmptyOperation: break;
                case IReturnOperation { ReturnedValue: { } value }:
                    Emit(value);
                    Add(Op.Return);
                    break;
                case IVariableDeclarationGroupOperation group:
                    foreach (var declaration in group.Declarations)
                    foreach (var d in declaration.Declarators)
                    {
                        if (d.Symbol is not { RefKind: RefKind.None, Type.SpecialType: SpecialType.System_Int32 } ||
                            declaration.Initializer != null) throw Reject();
                        int slot = locals.Count;
                        locals.Add(d.Symbol, slot);
                        if (d.Initializer != null)
                        {
                            Emit(d.Initializer.Value);
                            Add(Op.StoreLocal, slot);
                        }
                    }
                    break;
                case IParameterReferenceOperation p:
                    if (p.Parameter.RefKind == RefKind.Ref)
                    {
                        Add(Op.Argument, p.Parameter.Ordinal);
                        if (!address) Add(Op.Read);
                    }
                    else Add(address ? Op.ArgumentAddress : Op.Argument, p.Parameter.Ordinal);
                    break;
                case ILocalReferenceOperation reference when locals.TryGetValue(reference.Local, out int index):
                    Add(address ? Op.LocalAddress : Op.Local, index);
                    break;
                case IExpressionStatementOperation { Operation: ISimpleAssignmentOperation { IsRef: false } set }:
                    // Plain by-value slots have no receiver evaluation or observable address.
                    // Keep the address on the stack for writes through a managed reference.
                    if (set.Target is ILocalReferenceOperation target && locals.TryGetValue(target.Local, out int localSlot))
                    {
                        Emit(set.Value);
                        Add(Op.StoreLocal, localSlot);
                    }
                    else if (set.Target is IParameterReferenceOperation { Parameter.RefKind: RefKind.None } destination)
                    {
                        Emit(set.Value);
                        Add(Op.StoreArgument, destination.Parameter.Ordinal);
                    }
                    else
                    {
                        Emit(set.Target, address: true);
                        Emit(set.Value);
                        Add(Op.Write);
                    }
                    break;
                case IExpressionStatementOperation { Operation: IInvocationOperation call }:
                    Emit(call);
                    Add(Op.Pop);
                    break;
                case IInvocationOperation invocation when invocation.Instance == null && !invocation.IsVirtual:
                    var callee = invocation.TargetMethod;
                    Check(callee);
                    if (invocation.Arguments.Length != callee.Parameters.Length) throw Reject();
                    for (int i = 0; i < invocation.Arguments.Length; i++)
                    {
                        var arg = invocation.Arguments[i];
                        if (arg.ArgumentKind != ArgumentKind.Explicit || arg.Parameter?.Ordinal != i ||
                            !arg.InConversion.IsIdentity || !arg.OutConversion.IsIdentity) throw Reject();
                        Emit(arg.Value, arg.Parameter.RefKind == RefKind.Ref);
                    }
                    if (ClampContract.Matches(callee, compilation))
                    {
                        Add(Op.Clamp);
                        break;
                    }
                    var ns = callee.ContainingNamespace;
                    var key = (ns.IsGlobalNamespace ? "" : ns.ToDisplayString(NamespaceFormat) + ".")
                              + callee.ContainingType.MetadataName + "." + callee.MetadataName;
                    bool local = SymbolEqualityComparer.Default.Equals(callee.ContainingAssembly, compilation.Assembly);
                    if (!local || callee.ContainingType.GetMembers(callee.Name).Length > 1)
                        key = MethodSelector.Qualify(key, callee.Parameters.Select(p => p.RefKind == RefKind.Ref));
                    Code.Add(new(Op.Call, site, Target: key,
                        Shape: new string(callee.Parameters.Select(p => p.RefKind == RefKind.Ref ? 'r' : 'v').ToArray()),
                        Assembly: local ? null : callee.ContainingAssembly.Identity.GetDisplayName()));
                    break;
                case IConditionalOperation { IsRef: false } choice:
                    Emit(choice.Condition);
                    int otherwise = Code.Count;
                    Add(Op.IfFalse);
                    Emit(choice.WhenTrue);
                    int end = Code.Count;
                    Add(Op.Branch);
                    Patch(otherwise);
                    if (choice.WhenFalse != null) Emit(choice.WhenFalse);
                    Patch(end);
                    break;
                case IWhileLoopOperation { ConditionIsTop: true, ConditionIsUntil: false, Condition: { } test } loop:
                    int start = Code.Count;
                    Emit(test);
                    int done = Code.Count;
                    Add(Op.IfFalse);
                    Emit(loop.Body);
                    Add(Op.Branch, start);
                    Patch(done);
                    break;
                case IUnaryOperation { OperatorKind: UnaryOperatorKind.Minus, OperatorMethod: null,
                    IsLifted: false, IsChecked: false, Operand.Type.SpecialType: SpecialType.System_Int32 } negative:
                    Emit(negative.Operand);
                    Add(Op.Neg);
                    break;
                case IUnaryOperation { OperatorKind: UnaryOperatorKind.Not, OperatorMethod: null, IsLifted: false } not
                    when not.Operand.Type?.SpecialType == SpecialType.System_Boolean:
                    Emit(not.Operand);
                    Add(Op.Constant);
                    Add(Op.Equal);
                    break;
                case IBinaryOperation { OperatorMethod: null, IsLifted: false } binary:
                    if (binary.OperatorKind is BinaryOperatorKind.ConditionalAnd or BinaryOperatorKind.ConditionalOr &&
                        binary.LeftOperand.Type?.SpecialType == SpecialType.System_Boolean)
                    {
                        Emit(binary.LeftOperand);
                        Add(Op.Dup);
                        int skip = Code.Count;
                        Add(binary.OperatorKind == BinaryOperatorKind.ConditionalAnd ? Op.IfFalse : Op.IfTrue);
                        Add(Op.Pop);
                        Emit(binary.RightOperand);
                        Patch(skip);
                        break;
                    }
                    if (binary.LeftOperand.Type?.SpecialType != SpecialType.System_Int32 ||
                        binary.RightOperand.Type?.SpecialType != SpecialType.System_Int32) throw Reject();
                    Emit(binary.LeftOperand);
                    Emit(binary.RightOperand);
                    Add(binary.OperatorKind switch
                    {
                        BinaryOperatorKind.Add => binary.IsChecked ? Op.AddChecked : Op.Add,
                        BinaryOperatorKind.Subtract => binary.IsChecked ? Op.SubChecked : Op.Sub,
                        BinaryOperatorKind.Multiply => binary.IsChecked ? Op.MulChecked : Op.Mul,
                        BinaryOperatorKind.Equals or BinaryOperatorKind.NotEquals => Op.Equal,
                        BinaryOperatorKind.GreaterThan or BinaryOperatorKind.LessThanOrEqual => Op.Greater,
                        BinaryOperatorKind.LessThan or BinaryOperatorKind.GreaterThanOrEqual => Op.Less,
                        _ => throw Reject()
                    });
                    if (binary.OperatorKind is BinaryOperatorKind.NotEquals or BinaryOperatorKind.LessThanOrEqual
                        or BinaryOperatorKind.GreaterThanOrEqual)
                    {
                        Add(Op.Constant);
                        Add(Op.Equal);
                    }
                    break;
                default: throw Reject();
            }
        }
    }
}
