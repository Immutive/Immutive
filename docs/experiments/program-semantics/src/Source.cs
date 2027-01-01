using System.Security.Cryptography;
using System.Runtime.InteropServices;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace Immutive.SemanticsAnalysis;

internal sealed partial class Source(CSharpCompilation compilation)
{
    internal bool IsSnapshot(CSharpCompilation? candidate) => ReferenceEquals(compilation, candidate);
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

    internal Body? Resolve(string key, CancellationToken token, bool words = false, bool predicate = false)
    {
        Validate(token);
        int separator = key.LastIndexOf('.');
        if (separator < 1) return null;
        var type = compilation.Assembly.GetTypeByMetadataName(key[..separator]);
        if (type == null) return null;
        var selector = MethodSelector.Parse(key[(separator + 1)..], words);
        var members = type.GetMembers(selector.Name);
        if (selector.Parameters != null)
            members = [.. members.OfType<IMethodSymbol>().Where(selector.Matches)];
        if (members is not [IMethodSymbol method])
            throw new Unsupported($"{key}: missing or ambiguous source method");
        if (predicate && (!words || method.ReturnType.SpecialType != SpecialType.System_Boolean ||
            method.Parameters is not [{ RefKind: RefKind.None }]))
            throw new Unsupported($"{key}: expected bool with one by-value integer");
        var scalar = predicate ? method.Parameters[0].Type.SpecialType : method.ReturnType.SpecialType;
        var kind = Check(method, words, scalar);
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

        var lower = new Lowering(compilation, token, words, kind, scalar);
        lower.Emit(block);
        bool[] refs = method.Parameters.Select(p => p.RefKind == RefKind.Ref).ToArray();
        // Include resolved bindings, checked flags, argument shapes and locations in validation.
        var code = lower.Code.ToArray();
        var version = Fingerprint(key, refs, lower.LocalCount, code, words ? kind : null, predicate);
        return new(key, version, refs, lower.LocalCount, code, kind, Predicate: predicate);
    }

    // This is a session-local fingerprint. Frame all strings by code unit count
    // (including null vs empty) and include every field of every lowered operation.
    private static string Fingerprint(string key, bool[] refs, int locals, Instruction[] code, WordKind? kind,
        bool predicate)
    {
        using var stream = new MemoryStream();
        using var output = new BinaryWriter(stream);
        void WriteText(string? value)
        {
            output.Write(value?.Length ?? -1);
            if (value != null) output.Write(MemoryMarshal.AsBytes(value.AsSpan()));
        }
        WriteText(key);
        if (kind.HasValue) output.Write((int)kind.Value);
        if (predicate) output.Write(-1); // impossible parameter count in the numeric format
        output.Write(refs.Length);
        foreach (bool r in refs) output.Write(r);
        output.Write(locals);
        output.Write(code.Length);
        foreach (var op in code)
        {
            output.Write((int)op.Code);
            WriteText(op.Location);
            output.Write(op.Operand);
            if (kind.HasValue) output.Write(op.Bits);
            WriteText(op.Target);
            WriteText(op.Shape);
            WriteText(op.Assembly);
        }
        return Convert.ToHexStringLower(SHA256.HashData(stream.GetBuffer().AsSpan(0, (int)stream.Length)));
    }

    private static WordKind Check(IMethodSymbol m, bool words, SpecialType scalar)
    {
        if (!m.IsStatic || m.MethodKind != MethodKind.Ordinary || m.IsGenericMethod ||
            m.IsVararg || m.IsAsync || m.IsAbstract || m.IsVirtual || m.IsExtern || m.IsExtensionMethod ||
            m.IsPartialDefinition || m.PartialDefinitionPart != null || m.PartialImplementationPart != null ||
            m.ContainingType is not { IsGenericType: false, ContainingType: null, IsFileLocal: false } ||
            m.RefKind != RefKind.None ||
            m.Parameters.Any(p => p.Type.SpecialType != scalar ||
                p.RefKind is not (RefKind.Ref or RefKind.None) || p.IsParams) ||
            m.GetAttributes().Any(a => a.AttributeClass?.Name is
                "MethodImplAttribute" or "UnmanagedCallersOnlyAttribute" or "ConditionalAttribute") ||
            (m.MethodImplementationFlags & System.Reflection.MethodImplAttributes.Synchronized) != 0)
            throw new Unsupported($"{m}: unsupported method");

        return scalar switch
        {
            SpecialType.System_Int32 => WordKind.Int32,
            SpecialType.System_UInt32 when words => WordKind.UInt32,
            SpecialType.System_Int64 when words => WordKind.Int64,
            SpecialType.System_UInt64 when words => WordKind.UInt64,
            _ => throw new Unsupported($"{m}: unsupported method")
        };
    }

    private sealed class Lowering(CSharpCompilation compilation, CancellationToken token, bool words,
        WordKind kind, SpecialType scalar)
    {
        private readonly Dictionary<ILocalSymbol, int> locals = new(SymbolEqualityComparer.Default);
        internal int LocalCount => locals.Count;
        internal List<Instruction> Code { get; } = [];
        private bool Wide => kind is WordKind.Int64 or WordKind.UInt64;
        private bool Unsigned => kind is WordKind.UInt32 or WordKind.UInt64;

        private Op? Arithmetic(BinaryOperatorKind operation, bool check) => operation switch
        {
            BinaryOperatorKind.Add => !check ? Op.Add : Unsigned ? Op.AddCheckedUnsigned : Op.AddChecked,
            BinaryOperatorKind.Subtract => !check ? Op.Sub : Unsigned ? Op.SubCheckedUnsigned : Op.SubChecked,
            BinaryOperatorKind.Multiply when !words => check ? Op.MulChecked : Op.Mul,
            BinaryOperatorKind.LeftShift when words => Op.Shl,
            BinaryOperatorKind.RightShift when words => Unsigned ? Op.ShrUnsigned : Op.Shr,
            BinaryOperatorKind.UnsignedRightShift when words => Op.ShrUnsigned,
            BinaryOperatorKind.Divide when words => Unsigned ? Op.DivUnsigned : Op.Div,
            BinaryOperatorKind.Remainder when words => Unsigned ? Op.RemUnsigned : Op.Rem,
            BinaryOperatorKind.And when words => Op.And,
            BinaryOperatorKind.Or when words => Op.Or,
            BinaryOperatorKind.ExclusiveOr when words => Op.Xor,
            _ => null
        };

        // Roslyn converts 1 in ulongValue - 1 and treats -1 in longValue + -1
        // as a unary operation. Compare both integers exactly, including UInt64.MaxValue.
        private static bool PreservesLiteral(IConversionOperation conversion)
        {
            var operand = conversion.Operand;
            return conversion.OperatorMethod == null &&
                operand is ILiteralOperation or IUnaryOperation { OperatorMethod: null, Operand: ILiteralOperation,
                    OperatorKind: UnaryOperatorKind.Minus or UnaryOperatorKind.Plus } &&
                operand.ConstantValue.Value is int or uint or long or ulong &&
                conversion.ConstantValue.Value is int or uint or long or ulong &&
                Convert.ToDecimal(operand.ConstantValue.Value) == Convert.ToDecimal(conversion.ConstantValue.Value);
        }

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

        // C# masks even negative counts. CLI shift instructions themselves
        // are only used with a count proven smaller than the value width.
        private void ShiftCount(IOperation count)
        {
            if (count.Type?.SpecialType != SpecialType.System_Int32)
                throw new Unsupported($"{Location(count)}: expected Int32 shift count");
            int mask = Wide ? 63 : 31;
            if (count.ConstantValue is { HasValue: true, Value: int k })
                Code.Add(new(Op.Constant, Location(count), k & mask));
            else
            {
                if (scalar != SpecialType.System_Int32)
                    throw new Unsupported($"{Location(count)}: mixed shift operands");
                Emit(count);
                Code.Add(new(Op.Constant, Location(count), mask));
                Code.Add(new(Op.And, Location(count)));
            }
        }

        private void Lower(IOperation node, bool address)
        {
            var site = Location(node);
            void Add(Op code, int operand = 0) => Code.Add(new(code, site, operand));
            Unsupported Reject() => new($"{site}: unsupported {node.Kind}");
            void Store(IOperation slot)
            {
                if (slot is IParameterReferenceOperation { Parameter.RefKind: RefKind.None } p)
                    Add(Op.StoreArgument, p.Parameter.Ordinal);
                else if (slot is ILocalReferenceOperation l && locals.TryGetValue(l.Local, out int index))
                    Add(Op.StoreLocal, index);
                else throw Reject();
            }
            if (address && node is not (IParameterReferenceOperation or ILocalReferenceOperation)) throw Reject();
            if (words && node is IConversionOperation conversion && !PreservesLiteral(conversion))
                throw Reject();
            if (!address && node.ConstantValue is { HasValue: true, Value: { } literal })
            {
                if (literal is bool flag)
                {
                    Add(Op.Constant, flag ? 1 : 0);
                    return;
                }
                if (words && node.Type?.SpecialType != scalar) throw Reject();
                switch (literal)
                {
                    case int i: Add(Op.Constant, i); return;
                    case uint i when words: Add(Op.Constant, unchecked((int)i)); return;
                    case long i when words: Code.Add(new(Op.Constant64, site, Bits: unchecked((ulong)i))); return;
                    case ulong i when words: Code.Add(new(Op.Constant64, site, Bits: i)); return;
                }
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
                        if (d.Symbol.RefKind != RefKind.None || d.Symbol.Type.SpecialType != scalar ||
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
                        if (!address) Add(Wide ? Op.Read64 : Op.Read);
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
                        Add(Wide ? Op.Write64 : Op.Write);
                    }
                    break;
                // Assignment as a *value* in a loop test. Retain the new
                // value only after a successful update of a plain slot.
                case ICompoundAssignmentOperation { OperatorMethod: null, IsLifted: false,
                    InConversion.IsIdentity: true, OutConversion.IsIdentity: true } modify
                    when words && scalar == SpecialType.System_Int32 && modify.Value.Type?.SpecialType == scalar:
                    if (Arithmetic(modify.OperatorKind, modify.IsChecked) is not { } arithmetic) throw Reject();
                    Emit(modify.Target);
                    if (arithmetic is Op.Shl or Op.Shr or Op.ShrUnsigned) ShiftCount(modify.Value);
                    else Emit(modify.Value);
                    Add(arithmetic);
                    Add(Op.Dup);
                    Store(modify.Target);
                    break;
                case IExpressionStatementOperation { Operation: IIncrementOrDecrementOperation
                    { OperatorMethod: null, IsLifted: false } step } when words && scalar == SpecialType.System_Int32:
                    Emit(step.Target);
                    Add(Op.Constant, 1);
                    Add(step.Kind == OperationKind.Increment
                        ? step.IsChecked ? Op.AddChecked : Op.Add
                        : step.IsChecked ? Op.SubChecked : Op.Sub);
                    Store(step.Target);
                    break;
                case IExpressionStatementOperation { Operation: ICompoundAssignmentOperation {
                    OperatorMethod: null, IsLifted: false, InConversion.IsIdentity: true, OutConversion.IsIdentity: true
                } update } when words:
                    if (update.Target.Type?.SpecialType != scalar ||
                        Arithmetic(update.OperatorKind, update.IsChecked) is not { } operation) throw Reject();
                    // Save the target address and its old value before evaluating the RHS.
                    // A checked failure or a throwing call bypasses the pending write.
                    Emit(update.Target, address: true);
                    Add(Op.Dup);
                    Add(Wide ? Op.Read64 : Op.Read);
                    if (operation is Op.Shl or Op.Shr or Op.ShrUnsigned) ShiftCount(update.Value);
                    else if (update.Value.Type?.SpecialType == scalar) Emit(update.Value);
                    else throw Reject();
                    Add(operation);
                    Add(Wide ? Op.Write64 : Op.Write);
                    break;
                case IExpressionStatementOperation { Operation: IInvocationOperation call }:
                    Emit(call);
                    Add(Op.Pop);
                    break;
                case IInvocationOperation invocation when invocation.Instance == null && !invocation.IsVirtual:
                    var callee = invocation.TargetMethod;
                    if (Check(callee, words, callee.ReturnType.SpecialType) != kind || invocation.Arguments.Length != callee.Parameters.Length)
                        throw Reject();
                    for (int i = 0; i < invocation.Arguments.Length; i++)
                    {
                        var arg = invocation.Arguments[i];
                        if (arg.ArgumentKind != ArgumentKind.Explicit || arg.Parameter?.Ordinal != i ||
                            !arg.InConversion.IsIdentity || !arg.OutConversion.IsIdentity) throw Reject();
                        Emit(arg.Value, arg.Parameter.RefKind == RefKind.Ref);
                    }
                    if (ClampContract.Matches(callee, compilation))
                    {
                        if (words) throw Reject();
                        Add(Op.Clamp);
                        break;
                    }
                    var ns = callee.ContainingNamespace;
                    var key = (ns.IsGlobalNamespace ? "" : ns.ToDisplayString(NamespaceFormat) + ".")
                              + callee.ContainingType.MetadataName + "." + callee.MetadataName;
                    bool local = SymbolEqualityComparer.Default.Equals(callee.ContainingAssembly, compilation.Assembly);
                    if (words || !local || callee.ContainingType.GetMembers(callee.Name).Length > 1)
                        key = MethodSelector.Qualify(key, callee.Parameters.Select(p => p.RefKind == RefKind.Ref), kind);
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
                case IUnaryOperation { OperatorKind: UnaryOperatorKind.BitwiseNegation, OperatorMethod: null,
                    IsLifted: false } complement when words && complement.Operand.Type?.SpecialType == scalar:
                    Emit(complement.Operand);
                    Add(Op.Not);
                    break;
                case IUnaryOperation { OperatorKind: UnaryOperatorKind.Minus, OperatorMethod: null,
                    IsLifted: false } negative when !Unsigned && negative.Operand.Type?.SpecialType == scalar:
                    if (negative.IsChecked)
                    {
                        if (!words) throw Reject();
                        Add(Wide ? Op.Constant64 : Op.Constant);
                    }
                    Emit(negative.Operand);
                    Add(negative.IsChecked ? Op.SubChecked : Op.Neg);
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
                    if (binary.LeftOperand.Type?.SpecialType != scalar) throw Reject();
                    Emit(binary.LeftOperand);
                    if (words && binary.OperatorKind is BinaryOperatorKind.LeftShift or
                        BinaryOperatorKind.RightShift or BinaryOperatorKind.UnsignedRightShift)
                        ShiftCount(binary.RightOperand);
                    else if (binary.RightOperand.Type?.SpecialType == scalar) Emit(binary.RightOperand);
                    else throw Reject();
                    Add(binary.OperatorKind switch
                    {
                        BinaryOperatorKind.Equals or BinaryOperatorKind.NotEquals => Op.Equal,
                        BinaryOperatorKind.GreaterThan or BinaryOperatorKind.LessThanOrEqual =>
                            Unsigned ? Op.GreaterUnsigned : Op.Greater,
                        BinaryOperatorKind.LessThan or BinaryOperatorKind.GreaterThanOrEqual =>
                            Unsigned ? Op.LessUnsigned : Op.Less,
                        _ => Arithmetic(binary.OperatorKind, binary.IsChecked) ?? throw Reject()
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
