using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;

namespace Immutive.Purity;

// Each marked method has its own search. Neither verdicts nor symbols survive an edit.
internal sealed partial class Inspection(Compilation compilation, CancellationToken token,
    Contracts contracts, Assumptions assumptions, System.Action<Diagnostic> reportUse, SemanticModel? rootModel = null)
{
    // Unseen, active and complete are mutually exclusive within this search.
    // Only the bounded scalar proofs below can be shared within a snapshot.
    private SearchState<IMethodSymbol> completed;
    private Dictionary<ISymbol, DataFlowAnalysis?>? flowCache;
    private readonly List<IMethodSymbol?> path = [];
    private Diagnostic? result;
    private string? effectPath, effectReason;
    private List<Location>? related;
    private const int RelatedLimit = 16;

    private bool Finished => assumptions.IsEmpty && result?.Descriptor == PurityAnalyzer.Effect &&
        related?.Count >= RelatedLimit;

    private Diagnostic? Complete() =>
        related == null ? result : Diagnostic.Create(PurityAnalyzer.Effect, result!.Location, result.Severity,
            additionalLocations: result.AdditionalLocations.Concat(related), properties: result.Properties,
            messageArgs: [effectPath!, effectReason!]);
    private Location root = Location.None;
    private Location firstCall = Location.None;
    private bool inRootInitializer;
    private int remaining = 4096;

    // Many searches see just one source type or a single leaf method.
    // Keep the first entry inline, including its active (false) state so
    // cycles still fail, and allocate a table only for additional symbols.
    private struct SearchState<T> where T : class, ISymbol
    {
        private T? first;
        private bool firstValue;
        private Dictionary<T, bool>? others;

        public bool TryGetValue(T symbol, out bool known)
        {
            if (SymbolEqualityComparer.Default.Equals(symbol, first))
            {
                known = firstValue;
                return true;
            }
            if (others != null) return others.TryGetValue(symbol, out known);
            known = false;
            return false;
        }

        public bool Set(T symbol, bool verified)
        {
            if (first == null || SymbolEqualityComparer.Default.Equals(symbol, first))
            {
                first = symbol;
                return firstValue = verified;
            }
            return (others ??= new(SymbolEqualityComparer.Default))[symbol] = verified;
        }
    }

    // The analyzer driver has already bound the entry tree. Use that same
    // model for operation, interceptor and data-flow queries in this search.
    private SemanticModel Model(SyntaxTree tree) =>
        rootModel?.SyntaxTree == tree ? rootModel : contracts.Model(compilation, tree);

    public Diagnostic? Check(IMethodSymbol method, Location entry)
    {
        root = entry;
        SetFactoryScope(method);
        Inspect(method, entry, 0);
        return Complete();
    }

    // A single actionable finding per entry point. Keep searching after an unsupported
    // expression so it cannot hide a known effect elsewhere in the same calculation.
    private void Report(DiagnosticDescriptor rule, Location site, string reason, string? referencedPath = null)
    {
        if (result?.Descriptor == PurityAnalyzer.Effect)
        {
            // Keep the original obligation, reason and call path. Link later
            // effects in this entry without reporting duplicate diagnostics.
            if (rule == PurityAnalyzer.Effect && !(related?.Count >= RelatedLimit))
            {
                var location = contracts.PureByDefault && path.Count > 1 ? firstCall : site;
                if (!location.Equals(result.Location) && !result.AdditionalLocations.Contains(location) &&
                    related?.Contains(location) != true)
                    (related ??= []).Add(location);
            }
            return;
        }
        if (result != null && (result.Descriptor == rule || rule == PurityAnalyzer.MayThrow)) return;
        // In assembly mode each method has its own obligation. Anchor an
        // indirect finding at this caller's edge so live document analysis
        // can show it even when the body is in a different or generated file.
        bool indirect = contracts.PureByDefault && path.Count > 1 && !site.Equals(firstCall);
        var displayPath = DisplayPath();
        if (referencedPath != null) displayPath += " -> " + referencedPath;
        if (rule == PurityAnalyzer.Effect) (effectPath, effectReason) = (displayPath, reason);
        if (consumer != null) referenceFinding = (displayPath, reason);
        result = Diagnostic.Create(rule, inRootInitializer ? root : indirect ? firstCall : site, contracts.Severity(rule),
            additionalLocations: inRootInitializer ? [site] : indirect ? [site, root] : path.Count > 1 ? [root] : null,
            properties: contracts.IncludeBlockers && rule == PurityAnalyzer.Unknown &&
                path.Count != 0 && path[0] is { MethodKind: MethodKind.Ordinary } entry
                ? new Inspection(compilation, token, contracts, assumptions, static _ => { }, rootModel).Blockers(entry)
                : null, messageArgs: [displayPath, reason]);
    }

    internal static bool Scalar(ITypeSymbol? type) => type?.SpecialType is
        SpecialType.System_Boolean or SpecialType.System_SByte or SpecialType.System_Byte or
        SpecialType.System_Int16 or SpecialType.System_UInt16 or SpecialType.System_Char or
        SpecialType.System_Int32 or SpecialType.System_UInt32 or SpecialType.System_Int64 or
        SpecialType.System_UInt64 or SpecialType.System_Single or SpecialType.System_Double or
        SpecialType.System_Decimal or SpecialType.System_String || type?.TypeKind == TypeKind.Enum;

    // Following a constructor can reenter the visitor via a field initializer
    // before seeing its body. Some hosts run analyzers on small worker stacks.
    private static bool HasStack()
    {
        try
        {
            RuntimeHelpers.EnsureSufficientExecutionStack();
            return true;
        }
        catch (System.InsufficientExecutionStackException)
        {
            return false;
        }
    }

    private void Inspect(IMethodSymbol method, Location site, int depth)
    {
        method = method.PartialImplementationPart ?? method;
        bool seen = completed.TryGetValue(method, out bool done);
        if (done) return;
        // Reuse only a successful, self-contained scalar body from this
        // compilation. Keep all argument, cancellation and budget checks.
        // Fall back near either limit to preserve diagnostic sites exactly.
        if (!seen && depth != 0 && contracts.ScalarHelper is { } proof &&
            ReferenceEquals(proof.Symbol, method) && proof.Cost <= remaining && depth + proof.Cost <= 16)
        {
            token.ThrowIfCancellationRequested();
            remaining -= proof.Cost;
            completed.Set(method, true);
            return;
        }
        if (path.Count == 1) firstCall = site;
        path.Add(method);
        if (seen)
        {
            Report(PurityAnalyzer.Unknown, site, "recursive call");
            path.RemoveAt(path.Count - 1);
            return;
        }

        completed.Set(method, false);
        if ((method.MethodImplementationFlags & MethodImplAttributes.Synchronized) != 0)
            Report(PurityAnalyzer.Unknown, site, "implicit synchronization");
        if (!SafeTypeInitialization(method.ContainingType) && Utf8Initializer(method.ContainingType) == null)
            Report(PurityAnalyzer.Unknown, site, "type initialization may have effects");

        if (depth >= 16 && !HasStack())
            Report(PurityAnalyzer.Unknown, site, "analysis stack limit reached");
        else if (method.MethodKind == MethodKind.Constructor)
            InspectConstructor(method, site, depth);
        else if (CallableBody(method, site) is { } body)
        {
            int before = remaining;
            Visit(body, method, depth);
            if (result == null && depth != 0 && before - remaining is > 0 and <= 15 &&
                Shareable(method, body))
                contracts.ScalarHelper = new(method, before - remaining);
        }

        completed.Set(method, true);
        path.RemoveAt(path.Count - 1);
    }

    // No calls, state, storage, implicit dispatch or caller-dependent facts.
    // A clean visit alone is insufficient: it could have reused a nested
    // proof or used an external assumption. Exclude those shapes entirely.
    private bool Shareable(IMethodSymbol method, IOperation body)
    {
        if (method is not { IsStatic: true, MethodKind: MethodKind.Ordinary, IsGenericMethod: false,
                ContainingType.IsGenericType: false, ContainingType.StaticConstructors.IsEmpty: true } ||
            !Scalar(method.ReturnType) || !assumptions.IsEmpty ||
            method.Parameters.Any(p => p.RefKind != RefKind.None || !Scalar(p.Type))) return false;
        foreach (var node in body.DescendantsAndSelf())
        {
            token.ThrowIfCancellationRequested();
            if (node is IMethodBodyOperation or IBlockOperation or IReturnOperation) continue;
            if (!Scalar(node.Type) || node is not (ILiteralOperation or IParameterReferenceOperation or
                    IUnaryOperation { OperatorMethod: null } or IBinaryOperation { OperatorMethod: null } or
                    IConversionOperation { OperatorMethod: null })) return false;
        }
        return true;
    }

    private IOperation? CallableBody(IMethodSymbol method, Location site)
    {
        // Linked files can have one syntax tree in two compilations. Never
        // bind a producer's body using the caller's aliases and references.
        if (!SymbolEqualityComparer.Default.Equals(method.ContainingAssembly, compilation.Assembly))
        {
            Report(PurityAnalyzer.Unknown, site, method.DeclaringSyntaxReferences.IsEmpty
                ? "external implementation unavailable in this compilation"
                : "cannot recheck this project reference in the current source snapshot");
            return null;
        }
        const string signature = "unsupported signature or dispatch: ";
        string? reason = method switch
        {
            { MethodKind: not (MethodKind.Ordinary or MethodKind.PropertyGet) } => "method kind",
            { IsGenericMethod: true } when !GenericHelper(method) => "generic method constraints or shape",
            { IsVirtual: true } or { IsAbstract: true } => "virtual or abstract member",
            { IsAsync: true } => "asynchronous method",
            { IsExtern: true } => "external method",
            { RefKind: not RefKind.None } => "by-reference result",
            _ => null
        };
        if (reason != null)
        {
            Report(PurityAnalyzer.Unknown, site, signature + reason);
            // An unsupported declaration prevents verification, but a known
            // effect in the actual source still matters to its author.
            if (method.IsAbstract || method.IsExtern) return null;
            if (method.MethodKind == MethodKind.LocalFunction)
                return (SourceBody(method) as ILocalFunctionOperation)?.Body;
            return method.MethodKind is MethodKind.Ordinary or MethodKind.PropertyGet or MethodKind.PropertySet
                ? SourceBody(method) : null;
        }
        IOperation? body = null;
        if (NullFallback(method) is { } empty) return empty;
        foreach (var p in method.Parameters)
        {
            if (SatisfiesParameter(method, p, ref body)) continue;
            Report(PurityAnalyzer.Unknown, site, p.RefKind != RefKind.None
                ? signature + $"by-reference parameter '{p.Name}'"
                : signature + $"parameter '{p.Name}' is not a verified input");
            // Retain PURE003 unless a more actionable finding is reached.
            return body ?? SourceBody(method);
        }

        // A synchronous validator has no result to verify. Check its receiver,
        // all inputs and the entire body just as for a value-returning method.
        if (!SatisfiesReceiver(method, ref body))
            Report(PurityAnalyzer.Unknown, site, signature + "receiver is not a verified read-only input");
        else if (!method.ReturnsVoid && !ParameterValue(method.ReturnType, method))
            Report(PurityAnalyzer.Unknown, site, signature + "result is not a verified value" + ResultDetail(method.ReturnType));
        if (method.AssociatedSymbol is IPropertySymbol property &&
            (StoredProperty(property) || ScalarSlot(property))) return null;
        body ??= SourceBody(method);
        if (body == null) Report(PurityAnalyzer.Unknown, site, "no source body in this compilation");
        return body;
    }

    private bool SatisfiesParameter(IMethodSymbol method, IParameterSymbol p, ref IOperation? body) =>
        p.RefKind == RefKind.None && (ParameterValue(p.Type, method) || Callback(p, method) ||
            CanLimit(method, p) && LimitedBody(body ??= SourceBody(method), p));

    private bool SatisfiesReceiver(IMethodSymbol method, ref IOperation? body) =>
        method.IsStatic || Receiver(method) ||
            CanLimit(method, null) && LimitedBody(body ??= SourceBody(method), null);

    private IOperation? SourceBody(IMethodSymbol method)
    {
        if (method.DeclaringSyntaxReferences is not { Length: 1 } sources ||
            !compilation.ContainsSyntaxTree(sources[0].SyntaxTree)) return null;
        var model = Model(sources[0].SyntaxTree);
        var syntax = sources[0].GetSyntax(token);
        return model.GetOperation(syntax, token);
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
            if (--remaining < 0 || level >= 128 || level >= 16 && !HasStack())
                Report(PurityAnalyzer.Unknown, op.Syntax.GetLocation(), "analysis limit reached");
            else if (Skipped(op))
            {
                // This part of the operation tree cannot execute.
            }
            // These nodes occur throughout every operation tree. Keep the
            // same budget, order and cancellation points while avoiding all
            // collection, builder and framework probes for simple wrappers.
            else if (op.Kind is OperationKind.MethodBody or OperationKind.ConstructorBody or
                     OperationKind.Block or OperationKind.Return or OperationKind.YieldReturn or OperationKind.YieldBreak or
                     OperationKind.ExpressionStatement or OperationKind.VariableDeclarationGroup or
                     OperationKind.VariableDeclaration or OperationKind.VariableInitializer ||
                     op is IArgumentOperation { ArgumentKind: ArgumentKind.Explicit, Parameter.RefKind: RefKind.None,
                         InConversion.IsUserDefined: false, OutConversion.IsUserDefined: false })
            {
                if (op.ChildOperations.Count != 0) children.Push(op.ChildOperations.GetEnumerator());
            }
            // Once unverified, reasoning about the value of these nodes
            // cannot improve the verdict. Walk their children in the same
            // order. Dispatch, state, delegates and writes always use their
            // usual checks, including when nested inside an operand.
            else if (result != null && result.Descriptor != PurityAnalyzer.MayThrow &&
                op.Kind is OperationKind.Literal or OperationKind.DefaultValue or OperationKind.LocalReference or
                    OperationKind.InstanceReference or OperationKind.ParameterReference or OperationKind.Argument or
                    OperationKind.VariableDeclarator or OperationKind.Conditional or OperationKind.Coalesce or
                    OperationKind.Switch or OperationKind.SwitchExpression or OperationKind.SwitchExpressionArm or
                    OperationKind.SwitchCase or OperationKind.Binary or OperationKind.Unary or
                    OperationKind.IsPattern or OperationKind.Loop or OperationKind.Throw or OperationKind.Branch or
                    OperationKind.IsType or OperationKind.TypeOf or OperationKind.Tuple or OperationKind.Conversion or
                    OperationKind.ConditionalAccess or OperationKind.ConditionalAccessInstance)
            {
                if (op.ChildOperations.Count != 0) children.Push(op.ChildOperations.GetEnumerator());
            }
            else if (op is IParameterReferenceOperation p)
            {
                if (!CapturedInput(p, owner) &&
                    !(p.Parameter.RefKind == RefKind.None &&
                      (SymbolEqualityComparer.Default.Equals(p.Parameter.ContainingSymbol, owner) &&
                          (ParameterValue(p.Type, owner) || limitedReads?.Contains(p) == true) ||
                       BoundParameter(p.Parameter, owner))) &&
                    !PrimaryInput(p.Parameter, owner))
                    Report(PurityAnalyzer.Unknown, p.Syntax.GetLocation(), $"unsupported {p.Kind}");
            }
            else if (op is IInvocationOperation query && TrySequence(query, owner, level) ||
                     TryCollection(op, owner, level) || TryHashCollection(op, owner, level))
            {
                // These visitors own their arguments and lambda bodies.
            }
            else if (op is IInvocationOperation generic &&
                     (TryGenericCall(generic, owner, level) || TryOrdinalEquality(generic, owner, level)))
            {
                // The helper's parameters and this invocation's lambdas have separate obligations.
            }
            else if (op is IAssignmentOperation assignment &&
                (assignment is ISimpleAssignmentOperation { IsRef: false } simple && Initialize(simple, owner) ||
                 assignment is IDeconstructionAssignmentOperation tuple && InitializeTuple(tuple, owner)))
            {
                // An assignment to fresh storage does not call its getter.
                // Continue with just the value, retaining the depth bound.
                children.Push(SkipTarget(assignment));
            }
            else if (op is IInvocationOperation invoke && InvokeLocal(invoke, owner, level))
            {
                // The callee is evaluated here, not when the delegate is declared.
                if (invoke.ChildOperations.Count != 0) children.Push(invoke.ChildOperations.GetEnumerator());
            }
            else if (Examine(op, owner, out var target))
            {
                if (target != null)
                {
                    Inspect(BindTarget(target, owner), op.Syntax.GetLocation(), level + 1);
                    if (result != null && op is IInvocationOperation caller && result.Descriptor != PurityAnalyzer.MayThrow)
                        InspectDirectCallbacks(caller, owner, level);
                }
                if (op.ChildOperations.Count != 0) children.Push(op.ChildOperations.GetEnumerator());
            }

            // Even after the highest-priority finding, audit later assumptions.
            while (true)
            {
                if (children.Count == start) return;
                var iterator = children.Pop();
                if (remaining < 0 || Finished ||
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
        if (op is ILocalReferenceOperation local && owner.MethodKind == MethodKind.AnonymousFunction &&
            captureOwner?.MethodKind == MethodKind.Ordinary && (Scalar(local.Type) || CalendarOrId(local.Type)) &&
            SymbolEqualityComparer.Default.Equals(local.Local.ContainingSymbol, captureOwner) &&
            StableInitializer(local.Local, allowCapture: true) != null) return false;
        if (LocalBuilder(op, owner)) return true;
        if (DirectEffect(op, owner)) return true;
        if (TryValidation(op, owner)) return true;
        if (TryFrameworkValue(op)) return true;
        // Keep disjoint operation families separate. A single C# pattern
        // switch over dozens of overlapping Roslyn interfaces emits a large
        // decision graph even for a compilation containing just one method.
        if (FlowOperation(op)) return true;
        if (op is IInvocationOperation call) return ExamineCall(call, owner, out target);
        if (op is IPropertyReferenceOperation property) return ExamineProperty(property, out target);
        if (op is IFieldReferenceOperation field) return ExamineField(field);
        if (op is IPatternOperation or IIsPatternOperation or IIsTypeOperation) return ExaminePattern(op);
        if (op is IConversionOperation conversion) return ExamineConversion(conversion, owner);
        switch (op)
        {
            case IVariableDeclaratorOperation { Symbol.RefKind: RefKind.None } decl when ParameterValue(decl.Symbol.Type, owner):
            case ISimpleAssignmentOperation { IsRef: false, Target: ILocalReferenceOperation }:
            case IConditionalOperation { IsRef: false, Condition.Type.SpecialType: SpecialType.System_Boolean }:
            case ICoalesceOperation { Type.SpecialType: SpecialType.System_String, ValueConversion.IsUserDefined: false }:
            // For s?.Length ?? fallback, visit both the string expression and the
            // fallback. Only the conditional access instance is known non-null.
            case ICoalesceOperation { Value: IConditionalAccessOperation, ValueConversion.IsUserDefined: false,
                Type.SpecialType: SpecialType.System_Int32 or SpecialType.System_Int64 }:
            case IConditionalAccessOperation { Operation.Type.SpecialType: SpecialType.System_String,
                WhenNotNull: IPropertyReferenceOperation { Property.Name: "Length", Instance: IConditionalAccessInstanceOperation } }:
                return true;
            // nameof does not evaluate its operand.
            case INameOfOperation:
            case IConditionalAccessInstanceOperation { Type.SpecialType: SpecialType.System_String }:
                return false;
            case IObjectOrCollectionInitializerOperation { Parent: IObjectCreationOperation or IWithOperation }:
                return true;
            case IWithOperation update:
                target = CheckWith(update);
                return true;
            case IObjectCreationOperation { Constructor: { } constructor }:
                if (contracts.Boundary(constructor)) ReportBoundary(op, constructor);
                else target = constructor;
                return true;
            case ILiteralOperation or IDefaultValueOperation when Scalar(op.Type):
            case IDefaultValueOperation when Opaque(op.Type, owner) || Row(op.Type) || Sequence(op.Type) ||
                BoundArgument(op.Type, owner) is { } argument && StorageInput(argument):
                return false;
            case ILocalReferenceOperation l when l.Local.RefKind == RefKind.None &&
                SymbolEqualityComparer.Default.Equals(l.Local.ContainingSymbol, owner.OriginalDefinition) && ParameterValue(op.Type, owner):
            case IInstanceReferenceOperation { ReferenceKind: InstanceReferenceKind.ContainingTypeInstance }
                when !owner.IsStatic && owner.MethodKind != MethodKind.AnonymousFunction &&
                     (Row(op.Type) || limitedReads?.Contains(op) == true):
                return false;
            // An omitted argument is a value from metadata. Inspect the bound
            // constant without treating the compiler's enum conversion as user code.
            case IArgumentOperation { ArgumentKind: ArgumentKind.DefaultValue, IsImplicit: true,
                Parameter.RefKind: RefKind.None, Value.ConstantValue.HasValue: true } optional
                when Scalar(optional.Parameter.Type):
                return false;
            case IUnaryOperation { OperatorMethod: null, IsLifted: false } unary when Scalar(op.Type):
                if (unary.IsChecked && unary.OperatorKind == UnaryOperatorKind.Minus && !op.ConstantValue.HasValue)
                    Report(PurityAnalyzer.MayThrow, op.Syntax.GetLocation(), "checked negation");
                return true;
            case IBinaryOperation { OperatorMethod: null, OperatorKind: BinaryOperatorKind.Add,
                Type.SpecialType: SpecialType.System_String } concat:
                if (concat.LeftOperand.Type?.SpecialType != SpecialType.System_String ||
                    concat.RightOperand.Type?.SpecialType != SpecialType.System_String)
                    Report(PurityAnalyzer.Unknown, op.Syntax.GetLocation(), "implicit object formatting");
                return true;
            case IBinaryOperation { OperatorMethod: null, IsLifted: false } binary when Scalar(op.Type):
                if (binary.OperatorKind is BinaryOperatorKind.Equals or BinaryOperatorKind.NotEquals &&
                    (Row(binary.LeftOperand.Type) || Row(binary.RightOperand.Type)))
                    Report(PurityAnalyzer.Unknown, op.Syntax.GetLocation(), "reference identity is not a value comparison");
                else if (Arithmetic.Risk(binary, symbol => StableInitializer(symbol) != null) is { } risk)
                    Report(PurityAnalyzer.MayThrow, op.Syntax.GetLocation(), risk);
                return true;
            default:
                return Unsupported(op);
        }
    }

    private bool ExaminePattern(IOperation op)
    {
        switch (op)
        {
            case IIsPatternOperation pattern when Input(pattern.Value.Type) || limitedReads?.Contains(pattern.Value) == true:
            case IIsTypeOperation test when limitedReads?.Contains(test.ValueOperand) == true && ConcreteTest(test.TypeOperand):
            case ITypePatternOperation testPattern when ConcreteTest(testPattern.MatchedType):
            case INegatedPatternOperation or IBinaryPatternOperation:
            case IConstantPatternOperation literal when Scalar(literal.Value.Type):
                return true;
            case IConstantPatternOperation { Value.ConstantValue: { HasValue: true, Value: null } }:
                return false;
            default:
                return Unsupported(op);
        }
    }

    private bool ExamineField(IFieldReferenceOperation op)
    {
        switch (op)
        {
            case IFieldReferenceOperation { Field.IsConst: true } when Scalar(op.Type):
            case IFieldReferenceOperation empty when CoreLibrary.IsEmptyField(empty.Field):
                return false;
            case IFieldReferenceOperation { Field: { IsStatic: true, IsReadOnly: true } slot }
                when ScalarSlot(slot) && SafeTypeInitialization(slot.ContainingType):
                return false;
            case IFieldReferenceOperation { Field: { IsStatic: true, IsReadOnly: false, IsConst: false } field }:
                State(op, field);
                return false;
            case IFieldReferenceOperation { Field: { IsStatic: false, IsReadOnly: true } field } read
                when (Row(field.ContainingType) || limitedReads?.Contains(read) == true) && Input(field.Type):
                CheckNull(read, read.Instance);
                return true;
            default:
                return Unsupported(op);
        }
    }

    private bool ExamineProperty(IPropertyReferenceOperation op, out IMethodSymbol? target)
    {
        target = null;
        switch (op)
        {
            case IPropertyReferenceOperation { Property.SetMethod: { } setter,
                Parent: ISimpleAssignmentOperation assignment } write when assignment.Target == write:
                // A plain assignment never evaluates the getter. Keep the
                // original unknown for custom or virtual storage.
                if (contracts.Boundary(setter)) ReportBoundary(write, setter);
                else if (MutableAutoProperty(write.Property)) State(write, write.Property);
                else
                {
                    Report(PurityAnalyzer.Unknown, write.Syntax.GetLocation(), "unverified property assignment");
                    if (!setter.IsVirtual && !setter.IsAbstract && !setter.IsOverride) target = setter;
                }
                return true;
            case IPropertyReferenceOperation { Property.GetMethod: { } get } access when contracts.Boundary(get):
                ReportBoundary(access, get);
                return true;
            case IPropertyReferenceOperation flag when SequenceFlag(flag.Property):
                return true;
            case IPropertyReferenceOperation { Property: { Name: "Length", IsStatic: false,
                ContainingType.SpecialType: SpecialType.System_String }, Instance: { } text }:
                if (!CoreLibrary.NonNullString(text))
                    Report(PurityAnalyzer.MayThrow, op.Syntax.GetLocation(), "string.Length (exclude null)");
                return true;
            case IPropertyReferenceOperation { Property: { IsIndexer: false, GetMethod: { } getter } property } access:
                CheckNull(access, access.Instance);
                if (Ambient(property) || MutableAutoProperty(property))
                    State(op, property);
                else if (limitedReads?.Contains(access) != true && !StoredProperty(property) && !CheckProjectReference(access, getter))
                    target = getter;
                return true;
            default:
                return Unsupported(op);
        }
    }

    private bool ExamineCall(IInvocationOperation op, IMethodSymbol owner, out IMethodSymbol? target)
    {
        target = null;
        switch (op)
        {
            case IInvocationOperation invocationAtBoundary when contracts.Boundary(invocationAtBoundary.TargetMethod):
                ReportBoundary(invocationAtBoundary, invocationAtBoundary.TargetMethod);
                return true;
            case IInvocationOperation { TargetMethod.MethodKind: MethodKind.Constructor } chain
                when owner.MethodKind == MethodKind.Constructor:
                if (chain.TargetMethod.ContainingType.SpecialType == SpecialType.System_Object &&
                    chain.Arguments.IsEmpty) return false;
                target = chain.TargetMethod;
                return true;
            case IInvocationOperation { IsVirtual: false } call when call.TargetMethod.IsStatic ||
                call.TargetMethod.MethodKind == MethodKind.LocalFunction ||
                call.TargetMethod.MethodKind == MethodKind.Ordinary &&
                (Row(call.TargetMethod.ContainingType) ||
                 call.Instance is IInstanceReferenceOperation or IParameterReferenceOperation && limitedReads?.Contains(call.Instance) == true):
                CheckNull(call, call.Instance);
                if (call.Syntax is InvocationExpressionSyntax invocation &&
                    Model(invocation.SyntaxTree).GetInterceptorMethod(invocation, token) != null)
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
                    {
                        if (!CheckProjectReference(call, call.TargetMethod)) target = call.TargetMethod;
                    }
                    else if (contract.UnmetCondition is { } requirement)
                        Report(PurityAnalyzer.Unknown, op.Syntax.GetLocation(), requirement);
                    else if (contract.ExceptionRisk is { } riskAtCall)
                        Report(PurityAnalyzer.MayThrow, op.Syntax.GetLocation(), riskAtCall);
                }
                return true;
            default:
                return Unsupported(op);
        }
    }

    private bool ExamineConversion(IConversionOperation op, IMethodSymbol owner)
    {
        switch (op)
        {
            case IConversionOperation when limitedReads?.Contains(op) == true && NullLiteral(op):
            case IConversionOperation { OperatorMethod: null, Type.SpecialType: SpecialType.System_String,
                Operand: ILiteralOperation { Type: null, ConstantValue: { HasValue: true, Value: null } } }:
                return false;
            // A throw expression never supplies a value to the conversion.
            case IConversionOperation { IsImplicit: true, OperatorMethod: null, Operand: IThrowOperation }:
            case IConversionOperation { IsImplicit: true, OperatorMethod: null, Operand: IObjectCreationOperation creation }
                when SymbolEqualityComparer.Default.Equals(creation.Type, op.Type):
            case IConversionOperation { IsImplicit: true, OperatorMethod: null, Conversion.IsUserDefined: false,
                Operand: IConditionalOperation conditional } when SymbolEqualityComparer.Default.Equals(conditional.Type, op.Type):
                return true;
            case IConversionOperation { IsImplicit: true, OperatorMethod: null, Operand: IDefaultValueOperation zero }
                when ParameterValue(op.Type, owner) && SymbolEqualityComparer.Default.Equals(zero.Type, op.Type):
            case IConversionOperation { OperatorMethod: null, ConstantValue: { HasValue: true, Value: null } }
                when ListType(op.Type):
                return false;
            case IConversionOperation { IsImplicit: true, OperatorMethod: null, Conversion.IsReference: true,
                Type.SpecialType: SpecialType.System_Object, Parent: IBinaryOperation test } operand when ListNullCheck(test):
                return !operand.ConstantValue.HasValue;
            case IConversionOperation { OperatorMethod: null, Conversion.IsUserDefined: false } cast
                when Scalar(cast.Operand.Type) && Scalar(op.Type):
                if (Arithmetic.Risk(cast))
                    Report(PurityAnalyzer.MayThrow, op.Syntax.GetLocation(), "numeric conversion");
                return true;
            default:
                return Unsupported(op);
        }
    }

    private bool Unsupported(IOperation op)
    {
        if (result == null || result.Descriptor == PurityAnalyzer.MayThrow)
        {
            if (EncodingOperation(op)) return true;
            Report(PurityAnalyzer.Unknown, op.Syntax.GetLocation(), $"unsupported {op.Kind}");
        }
        // These bodies are not evaluated by declaring them.
        return op is not (ILocalFunctionOperation or IAnonymousFunctionOperation);
    }

    // A by-value parameter can still be overwritten or aliased inside a method.
    // Compute flow only for conditionally trusted calls that depend on a guard.
    private DataFlowAnalysis? ParameterFlow(IParameterReferenceOperation reference)
    {
        var parameter = reference.Parameter;
        var flows = flowCache ??= new(SymbolEqualityComparer.Default);
        if (!flows.TryGetValue(parameter.ContainingSymbol, out var flow))
        {
            SyntaxNode? body = parameter.ContainingSymbol.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax(token) switch
            {
                MethodDeclarationSyntax method => (SyntaxNode?)method.Body ?? method.ExpressionBody?.Expression,
                ConstructorDeclarationSyntax { Initializer: null } ctor => (SyntaxNode?)ctor.Body ?? ctor.ExpressionBody?.Expression,
                LambdaExpressionSyntax lambda => lambda.Body,
                _ => null
            };
            if (body == null) return null;
            flow = Model(body.SyntaxTree).AnalyzeDataFlow(body);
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
        if (path.Count > 1 || inRootInitializer)
        {
            related = related.Insert(0, site);
            site = root;
        }
        reportUse(Diagnostic.Create(PurityAnalyzer.Assumed, site, additionalLocations: related,
            properties: null, messageArgs: [DisplayPath(), contract.Description]));
    }

    // Successful searches need no display strings. Preserve the path
    // at the moment we issue a diagnostic, before unwinding nested calls.
    private string DisplayPath() =>
        path.Count == 1 ? PathName(path[0]) : string.Join(" -> ", path.Select(PathName));

    private static string PathName(IMethodSymbol? method) => method == null ? "lambda" : MemberName(method);

    private static string MemberName(IMethodSymbol method) => method.ContainingType.Name + "." +
        (method.MethodKind == MethodKind.Constructor ? method.ContainingType.Name : method.AssociatedSymbol?.Name ?? method.Name);

    private void ReportBoundary(IOperation operation, IMethodSymbol method) =>
        Report(PurityAnalyzer.Effect, operation.Syntax.GetLocation(), $"calls [Impure] {MemberName(method)}");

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

    private bool MutableAutoProperty(IPropertySymbol property) =>
        property.IsStatic && property.SetMethod != null &&
        property.DeclaringSyntaxReferences is { Length: 1 } sources &&
        sources[0].GetSyntax(token) is PropertyDeclarationSyntax { AccessorList: { } list } &&
        list.Accessors.All(a => a.Body == null && a.ExpressionBody == null);
}
