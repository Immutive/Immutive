using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.FlowAnalysis;
using Microsoft.CodeAnalysis.Operations;
using static Outcome;

enum Outcome { NotTarget, Local, Violation, Unknown }
readonly record struct Finding(Outcome Kind, SyntaxNode? Site = null);

// Restricted model: one immutable Boolean controls all branches. Enumerate both
// inputs, including repeated uses of the same condition, without joining aliases.
sealed class Inspection(IAssemblySymbol package)
{
    readonly IMethodSymbol move = package.GetTypeByMetadataName("Immutive.ValueCollections.ValueArray`1")!
        .GetMembers("UnsafeMoveFrom").OfType<IMethodSymbol>().Single(m => m.Parameters[0].RefKind == RefKind.Ref);

    bool IsMove(IInvocationOperation call) =>
        SymbolEqualityComparer.Default.Equals(call.TargetMethod.OriginalDefinition, move);

    internal Finding Check(IMethodBodyOperation body, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        if (body.Syntax.Span.Length > 4096) return new(Unknown);
        if (!body.Descendants().OfType<IInvocationOperation>().Any(IsMove)) return new(NotTarget);
        if (body.Syntax is not MethodDeclarationSyntax method ||
            body.SemanticModel!.GetDeclaredSymbol(method, token) is not IMethodSymbol
            { IsStatic: true, IsAsync: false, Parameters: [{ Type.SpecialType: SpecialType.System_Boolean, RefKind: RefKind.None }] } ||
            method.DescendantNodes().Any(n => n is TryStatementSyntax or LocalFunctionStatementSyntax
                or AnonymousFunctionExpressionSyntax or UsingStatementSyntax or LockStatementSyntax))
            return new(Unknown);
        var graph = ControlFlowGraph.Create(body, token);
        var left = Follow(graph, false, token);
        var right = Follow(graph, true, token);
        return left.Kind == right.Kind && left.Site?.Span == right.Site?.Span ? left : new(Unknown);
    }

    // Bounds belong to the view. Ownership moves for the entire array, even for disjoint slices.
    sealed class Region(int length, Region? owner = null)
    {
        public int Length => length;
        Region Storage => owner ?? this;
        bool moved;
        public bool Moved => Storage.moved;
        public void Move() => Storage.moved = length != 0;

        public Region? Slice(IInvocationOperation call, int first)
        {
            var args = call.Arguments.AsSpan()[first..];
            if (args.Length == 0) return this;
            if (args.Length > 2 || args[0].Parameter?.Ordinal != first ||
                args[0].Value is not ILiteralOperation { ConstantValue.Value: int start } ||
                start < 0 || start >= length) return null;
            int remaining = length - start;
            if (args.Length == 1) return new(remaining, Storage);
            return args[1].Value is ILiteralOperation { ConstantValue.Value: int size } &&
                size > 0 && size <= remaining ? new(size, Storage) : null;
        }
    }

    Finding Follow(ControlFlowGraph graph, bool flag, CancellationToken token)
    {
        Dictionary<ILocalSymbol, Region> aliases = new(SymbolEqualityComparer.Default);
        Dictionary<ILocalSymbol, int> snapshots = new(SymbolEqualityComparer.Default);
        Region? Slot(IOperation? op) => op is ILocalReferenceOperation local ? aliases.GetValueOrDefault(local.Local) : null;
        static bool Builtin(ITypeSymbol? type, string metadataName) =>
            type?.MetadataName == metadataName && type.ContainingNamespace.ToDisplayString() == "System" &&
            type.ContainingAssembly.Name == "System.Private.CoreLib";
        static bool Scalar(ITypeSymbol? type) => type?.SpecialType is SpecialType.System_Int32 or SpecialType.System_Double;
        static bool InRange(IOperation op, int length) =>
            op is ILiteralOperation { ConstantValue.Value: int index } && index >= 0 && index < length;
        Region? View(IOperation? op) => op switch
        {
            IArrayCreationOperation
            {
                DimensionSizes: [ILiteralOperation { ConstantValue.Value: int size }],
                Initializer: null, Type: IArrayTypeSymbol a
            } when Scalar(a.ElementType) && size > 0 => new(size),
            IPropertyReferenceOperation p when p.Property.Name == "Span" && Builtin(p.Instance?.Type, "Memory`1")
                => View(p.Instance),
            IInvocationOperation call when call.TargetMethod.Name is "AsSpan" or "AsMemory" &&
                Builtin(call.TargetMethod.ContainingType, "MemoryExtensions") &&
                call.Arguments is [{ Parameter.Ordinal: 0, Value.Type: IArrayTypeSymbol } array, ..]
                => Slot(array.Value)?.Slice(call, 1),
            IInvocationOperation call when call.TargetMethod.Name == "Slice" &&
                (Builtin(call.TargetMethod.ContainingType, "Span`1") || Builtin(call.TargetMethod.ContainingType, "Memory`1"))
                => View(call.Instance)?.Slice(call, 0),
            IConversionOperation c when Builtin(c.Type, "Span`1") || Builtin(c.Type, "Memory`1") => View(c.Operand),
            _ => Slot(op)
        };
        Region? Element(IOperation op) => op switch
        {
            IArrayElementReferenceOperation a when a.Indices is [var index] &&
                Slot(a.ArrayReference) is { } r && InRange(index, r.Length) => r,
            IPropertyReferenceOperation p when p.Property.IsIndexer && Builtin(p.Instance?.Type, "Span`1") &&
                p.Arguments is [var arg] && View(p.Instance) is { } r && InRange(arg.Value, r.Length) => r,
            _ => null
        };
        static IOperation Numeric(IOperation value) => value is IConversionOperation c && c.Conversion.IsNumeric
            ? c.Operand : value;

        var block = graph.Blocks[0];
        while (block is not null)
        {
            token.ThrowIfCancellationRequested();
            foreach (var operation in block.Operations)
            {
                var op = operation is IExpressionStatementOperation stmt ? stmt.Operation : operation;
                if (op is not ISimpleAssignmentOperation { IsRef: false } assign) return new(Unknown);
                var target = assign.Target;
                var rhs = assign.Value;
                if (target is ILocalReferenceOperation { Local.RefKind: RefKind.None } to)
                {
                    if (rhs is IInvocationOperation call && IsMove(call) &&
                        call.Arguments is [{ Value: ILocalReferenceOperation source }, { ArgumentKind: ArgumentKind.DefaultValue }] &&
                        Slot(source) is { } origin)
                    {
                        if (origin.Moved) return new(Violation, source.Syntax);
                        origin.Move();
                        aliases[source.Local] = new(0); // The ref slot now points at the empty replacement.
                        snapshots[to.Local] = origin.Length;
                    }
                    else if (View(rhs) is { } from)
                    {
                        if (from.Moved) return new(Violation, rhs.Syntax);
                        aliases[to.Local] = from;
                    }
                    else return new(Unknown);
                }
                else if (target is IDiscardOperation)
                {
                    var read = rhs is IPropertyReferenceOperation { Property.Name: "Length", Instance: { Type: IArrayTypeSymbol } a }
                        ? Slot(a) : Element(rhs);
                    if (read is null) return new(Unknown);
                    if (read.Moved) return new(Violation, rhs.Syntax);
                }
                else if (Element(target) is { } written && Numeric(rhs) is ILiteralOperation lit && Scalar(lit.Type))
                {
                    if (written.Moved) return new(Violation, target.Syntax);
                }
                else return new(Unknown);
            }

            if (block.FallThroughSuccessor?.Semantics == ControlFlowBranchSemantics.Return)
                return block.BranchValue is { } value && Numeric(value) is IPropertyReferenceOperation
                { Property.IsIndexer: true, Instance: ILocalReferenceOperation result, Arguments: [var index] }
                    && snapshots.TryGetValue(result.Local, out var size) && InRange(index.Value, size) ? new(Local) : new(Unknown);
            var edge = block.FallThroughSuccessor;
            if (block.ConditionKind != ControlFlowConditionKind.None)
            {
                if (block.BranchValue is not IParameterReferenceOperation) return new(Unknown);
                if (flag == (block.ConditionKind == ControlFlowConditionKind.WhenTrue)) edge = block.ConditionalSuccessor;
            }
            if (edge?.Destination is not { } next || next.Ordinal <= block.Ordinal) return new(Unknown);
            block = next;
        }
        return new(Unknown);
    }
}
