using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace Immutive.Purity;

internal sealed partial class Inspection
{
    private System.Collections.Generic.HashSet<SyntaxNode>? deadStatements;

    // Fold only operations whose language semantics rule out evaluation.
    // Still visit the condition itself, including any calls on the left.
    private bool Skipped(IOperation op)
    {
        if (op is IInvocationOperation call && Omitted(call)) return true;
        switch (op.Parent)
        {
            case IConditionalOperation branch when op != branch.Condition && Truth(branch.Condition) is bool test:
                return op == (test ? branch.WhenFalse : branch.WhenTrue);
            case IBinaryOperation { OperatorMethod: null, IsLifted: false } binary when
                op == binary.RightOperand && binary.OperatorKind is
                    BinaryOperatorKind.ConditionalAnd or BinaryOperatorKind.ConditionalOr:
                return Truth(binary.LeftOperand) == (binary.OperatorKind == BinaryOperatorKind.ConditionalOr);
            case IConditionalAccessOperation access when access.WhenNotNull == op:
                return access.Operation.ConstantValue is { HasValue: true, Value: null };
            case ICoalesceOperation coalesce when op == coalesce.WhenNull:
                return Present(coalesce.Value);
            case IWhileLoopOperation loop:
                if (loop.ConditionIsTop) return op == loop.Body && loop.Condition != null && Truth(loop.Condition) == false;
                return op == loop.Condition && NoIteration(loop.Body);
            case IForLoopOperation loop when op == loop.Body || loop.AtLoopBottom.Contains(op):
                return loop.Condition != null && Truth(loop.Condition) == false ||
                    op != loop.Body && NoIteration(loop.Body);
            case ISwitchExpressionArmOperation arm when arm.Value == op || arm.Guard == op:
                return arm.Value == op && arm.Guard != null && Truth(arm.Guard) == false ||
                    arm.Parent is ISwitchExpressionOperation { Value: { } value } &&
                    arm.Pattern is IConstantPatternOperation { Value: { } match } &&
                    value.ConstantValue.HasValue && match.ConstantValue.HasValue &&
                    SymbolEqualityComparer.Default.Equals(value.Type, match.Type) &&
                    !Equals(value.ConstantValue.Value, match.ConstantValue.Value);
            case IBlockOperation or ISwitchCaseOperation when op.Syntax is StatementSyntax statement:
                return Unreachable(statement);
            default:
                return false;
        }
    }

    private static bool? Truth(IOperation value, int depth = 0)
    {
        if (value.ConstantValue is { HasValue: true, Value: bool b }) return b;
        if (depth >= 8) return null;
        if (value is IBinaryOperation { OperatorMethod: null, IsLifted: false } binary &&
            binary.OperatorKind is BinaryOperatorKind.ConditionalAnd or BinaryOperatorKind.ConditionalOr &&
            binary.Type?.SpecialType == SpecialType.System_Boolean)
        {
            var stop = binary.OperatorKind == BinaryOperatorKind.ConditionalOr;
            if (binary.RightOperand.ConstantValue is { HasValue: true, Value: bool right } && right == stop ||
                Truth(binary.LeftOperand, depth + 1) == stop) return stop;
        }
        return null;
    }

    private static bool Present(IOperation value, int depth = 0)
    {
        if (value.ConstantValue is { HasValue: true, Value: not null }) return true;
        if (depth >= 8) return false;
        if (value.Type is { IsValueType: true } type &&
            type.OriginalDefinition.SpecialType != SpecialType.System_Nullable_T) return true;
        return value switch
        {
            IConversionOperation { Conversion.IsNullable: true, OperatorMethod: null } lift =>
                Present(lift.Operand, depth + 1),
            IConditionalAccessOperation access => Present(access.Operation, depth + 1) &&
                Present(access.WhenNotNull, depth + 1),
            ICoalesceOperation { ValueConversion.IsUserDefined: false } coalesce =>
                Present(coalesce.WhenNull, depth + 1),
            IConditionalOperation { WhenFalse: { } other } choice =>
                Present(choice.WhenTrue, depth + 1) && Present(other, depth + 1),
            _ => false
        };
    }

    private bool NoIteration(IOperation body)
    {
        if (body.Syntax is not StatementSyntax syntax) return false;
        return contracts.Unreachable(Model(syntax.SyntaxTree), syntax, token, iteration: true);
    }

    private bool Unreachable(StatementSyntax statement)
    {
        if (statement is LabeledStatementSyntax or LocalFunctionStatementSyntax) return false;
        // Control flow is a property of the bound source, not the caller.
        if (statement.Parent is SwitchSectionSyntax section)
        {
            if (section.Parent is not SwitchStatementSyntax sw ||
                !Model(sw.SyntaxTree).GetConstantValue(sw.Expression, token).HasValue) return false;
            return contracts.Unreachable(Model(statement.SyntaxTree), statement, token);
        }
        if (statement.Parent is not BlockSyntax block) return false;
        if (deadStatements?.Contains(statement) == true) return true;
        var previous = statement.GetFirstToken().GetPreviousToken().Parent;
        if (previous is not (ReturnStatementSyntax or ThrowStatementSyntax or BreakStatementSyntax or
            ContinueStatementSyntax or GotoStatementSyntax or BlockSyntax or SwitchStatementSyntax)) return false;
        // Most early returns are guarded. If the guard can be false it
        // cannot make the next statement unreachable on its own.
        var outer = previous is BlockSyntax closing ? closing.Parent : previous.Parent;
        if (outer is IfStatementSyntax { Else: null } guard && guard.Parent == block &&
            Model(guard.SyntaxTree).GetConstantValue(guard.Condition, token) is not { HasValue: true, Value: true })
            return false;
        if (!contracts.Unreachable(Model(statement.SyntaxTree), statement, token)) return false;
        int i = block.Statements.IndexOf(statement);
        if (i < 0) return false;
        for (int j = i + 1; j < block.Statements.Count && j - i < remaining; j++)
        {
            token.ThrowIfCancellationRequested();
            if (block.Statements[j] is LabeledStatementSyntax) break;
            (deadStatements ??= []).Add(block.Statements[j]);
        }
        return true;
    }

    // A call omitted by ConditionalAttribute does not evaluate its arguments.
    // The symbols come from the caller's file, including #define / #undef.
    private bool Omitted(IInvocationOperation call)
    {
        var target = call.TargetMethod;
        if (!target.IsConditional || !target.ReturnsVoid) return false;
        bool found = false;
        for (IMethodSymbol? method = target; method != null; method = method.OverriddenMethod)
        {
            token.ThrowIfCancellationRequested();
            foreach (var attribute in method.GetAttributes())
            {
                if (attribute.AttributeClass is not { Name: "ConditionalAttribute" } type ||
                    !FrameworkType(type, "System.Diagnostics.ConditionalAttribute")) continue;
                if (attribute.ConstructorArguments.Length != 1 || attribute.ConstructorArguments[0].Value is not string symbol) return false;
                found = true;
                var tree = call.Syntax.SyntaxTree;
                bool defined = tree.Options.PreprocessorSymbolNames.Contains(symbol);
                var top = tree.GetRoot(token);
                if (top.ContainsDirectives)
                    foreach (var trivia in top.GetFirstToken(includeZeroWidth: true).LeadingTrivia)
                    {
                        token.ThrowIfCancellationRequested();
                        if (trivia.IsKind(SyntaxKind.DefineDirectiveTrivia) &&
                            trivia.GetStructure() is DefineDirectiveTriviaSyntax { IsActive: true } add &&
                            add.Name.ValueText == symbol) defined = true;
                        if (trivia.IsKind(SyntaxKind.UndefDirectiveTrivia) &&
                            trivia.GetStructure() is UndefDirectiveTriviaSyntax { IsActive: true } remove &&
                            remove.Name.ValueText == symbol) defined = false;
                    }
                if (defined) return false;
            }
        }
        return found;
    }

    private bool InvokeLocal(IInvocationOperation call, IMethodSymbol owner, int level)
    {
        if (call.TargetMethod.MethodKind != MethodKind.DelegateInvoke || call.Instance == null ||
            level >= 128 || !HasStack()) return false;
        var value = call.Instance;
        if (value is ILocalReferenceOperation reference && StableInitializer(reference.Local) is { } init)
        {
            var model = Model(init.SyntaxTree);
            if (model.GetSymbolInfo(init.Value, token).Symbol is IMethodSymbol target &&
                contracts.Boundary(target))
            {
                ReportBoundary(call, target);
                return true;
            }
            value = model.GetOperation(init.Value, token);
        }
        if (value is IDelegateCreationOperation creation) value = creation.Target;
        if (value is not IAnonymousFunctionOperation function) return false;
        // Finding an effect is useful even when storage of the delegate
        // precludes a positive purity proof.
        Report(PurityAnalyzer.Unknown, call.Syntax.GetLocation(), "delegate invocation");
        VisitLambda(function, owner, level + 1);
        return true;
    }

    // A helper with an unverified delegate parameter can still execute a
    // known lambda. Recheck each call independently, even when its helper
    // was already visited. A stored or merely forwarded value is not a call.
    private void InspectDirectCallbacks(IInvocationOperation call, IMethodSymbol owner, int level)
    {
        var target = call.TargetMethod;
        if (conditionBudget <= 0 || target.IsGenericMethod || call.IsVirtual || target.IsAsync ||
            target.MethodKind != MethodKind.Ordinary || !HasStack()) return;
        foreach (var argument in call.Arguments)
        {
            if (argument is not { Parameter: { RefKind: RefKind.None } parameter,
                Value: IDelegateCreationOperation { Target: IAnonymousFunctionOperation lambda } }) continue;
            if (SourceBody(target) is not { } body) return;
            foreach (var node in body.DescendantsAndSelf())
            {
                token.ThrowIfCancellationRequested();
                if (--conditionBudget < 0) return;
                if (node is not IParameterReferenceOperation { Parent: IInvocationOperation invoke } read ||
                    invoke.Instance != read || invoke.TargetMethod.MethodKind != MethodKind.DelegateInvoke ||
                    !SymbolEqualityComparer.Default.Equals(read.Parameter, parameter) || !Stable(read) ||
                    ExcludedByArgument(read, call, target, null) || !DirectPath(read)) continue;
                VisitLambda(lambda, owner, level + 1);
                break;
            }
        }

        bool DirectPath(IOperation child)
        {
            for (IOperation? item = child; item != null; item = item.Parent)
                if (--conditionBudget < 0 || item is IAnonymousFunctionOperation or ILocalFunctionOperation or
                    INameOfOperation || Skipped(item)) return false;
            return true;
        }
    }

    private bool DirectEffect(IOperation operation, IMethodSymbol owner)
    {
        switch (operation)
        {
            case IInvocationOperation call when CurrentCultureCall(call) && !InterceptedQuery(call):
                Report(PurityAnalyzer.Effect, call.Syntax.GetLocation(),
                    $"uses the current culture in {MemberName(call.TargetMethod)}");
                return true;
            case IInvocationOperation call when ExternalAction(call) && !InterceptedQuery(call):
                Report(PurityAnalyzer.Effect, call.Syntax.GetLocation(), $"calls {MemberName(call.TargetMethod)}");
                return true;
            case IPropertyReferenceOperation access when AmbientState(access.Property) ||
                access.Property.Name == "LocalTimeZone" &&
                FrameworkType(access.Property.ContainingType, "System.TimeProvider") && SystemClock(access.Instance):
                State(access, access.Property);
                return true;
            case IObjectCreationOperation { Constructor: { Parameters.Length: 0, ContainingType.Name: "Random" } ctor }
                when FrameworkType(ctor.ContainingType, "System.Random"):
                Report(PurityAnalyzer.Effect, operation.Syntax.GetLocation(), "creates an unseeded Random");
                return true;
            case IAssignmentOperation assignment:
                return ExternalWrite(assignment.Target, owner);
            case IIncrementOrDecrementOperation update:
                return ExternalWrite(update.Target, owner);
            default:
                return false;
        }
    }

    // Only classify storage that is visibly shared with the caller.
    // Constructing or mutating a local value is not evidence of an effect.
    private bool ExternalWrite(IOperation target, IMethodSymbol owner)
    {
        // A helper's parameter may point to a fresh local in its caller.
        // 'out' can be another result and remains unverified.
        if (path.Count > 1) return false;
        string? name = target switch
        {
            IParameterReferenceOperation { Parameter.RefKind: RefKind.Ref } p => p.Parameter.Name,
            IArrayElementReferenceOperation array => SharedInput(array.ArrayReference)?.Name,
            IFieldReferenceOperation { Instance: { } instance } field when Shared(instance) => field.Field.Name,
            IPropertyReferenceOperation { Instance: { } instance } property when Shared(instance) &&
                AutomaticProperty(property.Property) => property.Property.Name,
            _ => null
        };
        if (name == null) return false;
        Report(PurityAnalyzer.Effect, target.Syntax.GetLocation(), $"writes {name}");
        return true;

        IParameterSymbol? SharedInput(IOperation value)
        {
            if (value is ILocalReferenceOperation alias && StableInitializer(alias.Local) is { } init)
                value = Model(init.SyntaxTree).GetOperation(init.Value, token) ?? value;
            return value is IParameterReferenceOperation input && (input.Parameter.RefKind == RefKind.Ref ||
                input.Type?.IsReferenceType == true && Stable(input)) ? input.Parameter : null;
        }

        bool Shared(IOperation instance) =>
            SharedInput(instance) != null ||
            instance is IInstanceReferenceOperation { ReferenceKind: InstanceReferenceKind.ContainingTypeInstance } &&
                owner.MethodKind == MethodKind.Ordinary && owner.ContainingType.IsReferenceType;
    }

    private bool AmbientState(IPropertySymbol property)
    {
        if (!property.IsStatic) return false;
        var type = property.ContainingType;
        return property.Name switch
        {
            "CurrentCulture" or "CurrentUICulture" => FrameworkType(type, "System.Globalization.CultureInfo"),
            "CurrentDirectory" or "CurrentManagedThreadId" or "ProcessId" or "MachineName" or "UserName" or
                "ProcessorCount" or "WorkingSet" or "CommandLine" or "ExitCode" or "ProcessPath" or
                "HasShutdownStarted" or "SystemDirectory" or "UserDomainName" or "OSVersion" or
                "SystemPageSize" or "UserInteractive" or "Is64BitOperatingSystem" or "Is64BitProcess" or
                "NewLine" or "StackTrace" or "Version"
                => FrameworkType(type, "System.Environment"),
            "Shared" => FrameworkType(type, "System.Random"),
            "Local" => FrameworkType(type, "System.TimeZoneInfo"),
            "BaseDirectory" or "TargetFrameworkName" => FrameworkType(type, "System.AppContext"),
            "In" or "Out" or "Error" or "KeyAvailable" or "IsInputRedirected" or "IsOutputRedirected" or
                "IsErrorRedirected" or "InputEncoding" or "OutputEncoding" or "WindowHeight" or "WindowWidth" or
                "ForegroundColor" or "BackgroundColor" or "Title" => ConsoleType(type),
            _ => false
        };
    }

    private bool ConsoleType(INamedTypeSymbol type) =>
        FrameworkType(type, "System.Console") || LibraryType(type, "System.Console", "System.Console");

    // The singleton alone does not read time. A caller-supplied provider can
    // return a fixed instant, so only recognize the actual system receiver.
    private bool SystemClock(IOperation? receiver)
    {
        if (receiver is ILocalReferenceOperation local && StableInitializer(local.Local) is { } init)
            receiver = Model(init.SyntaxTree).GetOperation(init.Value, token);
        return receiver is IPropertyReferenceOperation { Property: { IsStatic: true, Name: "System" } property }
            && FrameworkType(property.ContainingType, "System.TimeProvider");
    }

    private bool CurrentCultureCall(IInvocationOperation call)
    {
        var method = call.TargetMethod;
        var type = method.ContainingType.SpecialType;
        var p = method.Parameters;
        if (type == SpecialType.System_Char)
            return method.IsStatic && method.Name is "ToUpper" or "ToLower" && p.Length == 1 &&
                p[0].Type.SpecialType == SpecialType.System_Char;
        if (type != SpecialType.System_String)
        {
            if (!CoreLibrary.Numeric(type)) return false;
            // Keep explicit providers and integer fast paths separate.
            if (method.Name == "Parse" && method.IsStatic)
                return p.Length == 1 && p[0].Type.SpecialType == SpecialType.System_String;
            return method.Name == "ToString" && !method.IsStatic &&
                type is SpecialType.System_Decimal or SpecialType.System_Double or SpecialType.System_Single &&
                (p.IsEmpty || p.Length == 1 && p[0].Type.SpecialType == SpecialType.System_String);
        }

        // Contains(string), Equals(string) and char searches default to ordinal.
        // A variable StringComparison is not evidence of a culture dependency.
        if (p.Length > 0 && p[p.Length - 1].Type is INamedTypeSymbol { Name: "StringComparison" } mode &&
            FrameworkType(mode, "System.StringComparison"))
            return Argument(call, p.Length - 1)?.ConstantValue.Value is
                (int)System.StringComparison.CurrentCulture or (int)System.StringComparison.CurrentCultureIgnoreCase;
        return method.Name switch
        {
            "ToUpper" or "ToLower" => p.IsEmpty,
            "Compare" => p.Length is 2 or 5 || p.Length is 3 or 6 &&
                p[p.Length - 1].Type.SpecialType == SpecialType.System_Boolean,
            "CompareTo" or "StartsWith" or "EndsWith" => p.Length == 1 &&
                p[0].Type.SpecialType == SpecialType.System_String,
            "IndexOf" or "LastIndexOf" => p.Length is >= 1 and <= 3 &&
                p[0].Type.SpecialType == SpecialType.System_String &&
                p.Skip(1).All(a => a.Type.SpecialType == SpecialType.System_Int32),
            _ => false
        };
    }

    private bool ExternalAction(IInvocationOperation call)
    {
        var method = call.TargetMethod;
        var type = method.ContainingType;
        // Resolve the actual BCL symbol. A similarly named source or extension
        // method must go through ordinary analysis.
        switch (type.Name)
        {
            case "Console":
                return method.Name is "Write" or "WriteLine" or "Read" or "ReadKey" or "ReadLine" or
                    "Clear" or "Beep" or "SetOut" or "SetIn" or "SetError" or "ResetColor" or
                    "SetCursorPosition" or "GetCursorPosition" or "SetWindowSize" or "SetWindowPosition" or
                    "OpenStandardInput" or "OpenStandardOutput" or "OpenStandardError" && ConsoleType(type);
            case "TimeProvider":
                return (method.Name is "GetUtcNow" or "GetLocalNow" or "GetTimestamp" or "CreateTimer" ||
                        method.Name == "GetElapsedTime" && method.Parameters.Length == 1) &&
                    FrameworkType(type, "System.TimeProvider") && SystemClock(call.Instance);
            case "TimeZoneInfo":
                return method.Name is "GetSystemTimeZones" or "FindSystemTimeZoneById" or
                    "TryFindSystemTimeZoneById" or "ClearCachedData" && FrameworkType(type, "System.TimeZoneInfo");
            case "AppContext":
                return method.Name is "GetData" or "SetData" or "TryGetSwitch" or "SetSwitch" &&
                    FrameworkType(type, "System.AppContext");
            case "Path":
                return method.Name is "GetRandomFileName" or "GetTempFileName" or "GetTempPath" &&
                    (FrameworkType(type, "System.IO.Path") || LibraryType(type, "System.IO.FileSystem", "System.IO.Path"));
            case "File":
            case "Directory":
                return method.Name is "Exists" or "WriteAllText" or "WriteAllLines" or "WriteAllBytes" or
                    "WriteAllTextAsync" or "WriteAllLinesAsync" or "WriteAllBytesAsync" or
                    "ReadAllText" or "ReadAllLines" or "ReadAllBytes" or "ReadAllTextAsync" or
                    "ReadAllLinesAsync" or "ReadAllBytesAsync" or "AppendAllText" or "AppendAllTextAsync" or
                    "AppendAllLines" or "AppendAllLinesAsync" or "Create" or "CreateDirectory" or
                    "Copy" or "Delete" or "Move" or "Open" or "OpenRead" or "OpenWrite" or "OpenText" or
                    "GetFiles" or "GetDirectories" or "GetCurrentDirectory" or "SetCurrentDirectory" or
                    "GetFileSystemEntries" or "EnumerateDirectories" or "EnumerateFiles" or
                    "EnumerateFileSystemEntries" or "GetLogicalDrives" or "CreateTempSubdirectory" or
                    "GetAttributes" or "SetAttributes" or "GetCreationTime" or "GetCreationTimeUtc" or
                    "GetLastAccessTime" or "GetLastAccessTimeUtc" or "GetLastWriteTime" or "GetLastWriteTimeUtc" or
                    "SetCreationTime" or "SetCreationTimeUtc" or "SetLastAccessTime" or "SetLastAccessTimeUtc" or
                    "SetLastWriteTime" or "SetLastWriteTimeUtc" or "CreateSymbolicLink" or "ResolveLinkTarget" or
                    "AppendText" or "CreateText" or "ReadLines" or "OpenHandle" or "Replace" or
                    "GetUnixFileMode" or "SetUnixFileMode" or "AppendAllBytes" or "AppendAllBytesAsync" &&
                    (FrameworkType(type, "System.IO." + type.Name) ||
                        LibraryType(type, "System.IO.FileSystem", "System.IO." + type.Name));
            case "Environment":
                return method.Name is "GetEnvironmentVariable" or "GetEnvironmentVariables" or
                    "SetEnvironmentVariable" or "GetCommandLineArgs" or "Exit" or "FailFast" or
                    "ExpandEnvironmentVariables" or "GetFolderPath" or "GetLogicalDrives" &&
                    FrameworkType(type, "System.Environment");
            case "Stopwatch":
                return (method.Name is "GetTimestamp" or "StartNew" ||
                        method.Name == "GetElapsedTime" && method.Parameters.Length == 1) &&
                    (FrameworkType(type, "System.Diagnostics.Stopwatch") ||
                     LibraryType(type, "System.Diagnostics.DiagnosticSource", "System.Diagnostics.Stopwatch"));
            case "Random":
                return method.Name is "Next" or "NextInt64" or "NextBytes" or "NextDouble" or "NextSingle" &&
                    (call.Instance is IParameterReferenceOperation input && Stable(input) ||
                     call.Instance is IFieldReferenceOperation { Field.IsStatic: true } ||
                     call.Instance is IPropertyReferenceOperation { Property.Name: "Shared" } r && AmbientState(r.Property)) &&
                    FrameworkType(type, "System.Random");
            case "Interlocked":
                return method.Name is "Increment" or "Decrement" or "Exchange" or "CompareExchange" or "Add" or "And" or "Or" &&
                    call.Arguments.Length != 0 && call.Arguments[0].Value is IFieldReferenceOperation { Field.IsStatic: true } &&
                    (FrameworkType(type, "System.Threading.Interlocked") ||
                     LibraryType(type, "System.Threading", "System.Threading.Interlocked"));
            default:
                return false;
        }
    }
}
