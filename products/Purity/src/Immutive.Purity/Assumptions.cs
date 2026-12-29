using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Operations;
using Microsoft.CodeAnalysis.Text;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;

namespace Immutive.Purity;

// Built once for this compilation, then read concurrently. Only the consumer's
// own declarations participate. Never reuse a verdict from a previous call.
internal sealed class Assumptions
{
    private readonly Dictionary<IMethodSymbol, ExternalContract> contracts = new(SymbolEqualityComparer.Default);
    private readonly Dictionary<(SyntaxTree, TextSpan), Diagnostic> errors = new();

    private readonly DiagnosticSeverity invalidSeverity;

    private Assumptions(Contracts policy) => invalidSeverity = policy.Severity(PurityAnalyzer.InvalidAssumption);
    internal static Assumptions None(Contracts policy) => new(policy);

    public bool IsEmpty => contracts.Count == 0;
    public Diagnostic? ErrorAt(SyntaxNode node) =>
        errors.TryGetValue((node.SyntaxTree, node.Span), out var diagnostic) ? diagnostic : null;

    public ExternalContract? For(IMethodSymbol method) =>
        contracts.TryGetValue(method, out var contract) ? contract : null;

    private void Reject(Location site, string target, string reason) =>
        errors[(site.SourceTree!, site.SourceSpan)] =
            Diagnostic.Create(PurityAnalyzer.InvalidAssumption, site, invalidSeverity,
                additionalLocations: null, properties: null, messageArgs: [target, reason]);

    public static Assumptions Read(Compilation compilation, Contracts policy, CancellationToken token)
    {
        var result = new Assumptions(policy);
        var consumer = compilation.Assembly;
        var always = consumer.GetTypeByMetadataName("Immutive.Purity.AssumePureAttribute");
        var conditional = consumer.GetTypeByMetadataName("Immutive.Purity.AssumePureWhenAttribute");
        var groups = new Dictionary<IMethodSymbol, List<Declaration>>(SymbolEqualityComparer.Default);
        foreach (var attribute in consumer.GetAttributes())
        {
            token.ThrowIfCancellationRequested();
            if (attribute.ApplicationSyntaxReference is not { } source || attribute.AttributeClass == null) continue;
            bool when = SymbolEqualityComparer.Default.Equals(attribute.AttributeClass, conditional);
            if (!when && !SymbolEqualityComparer.Default.Equals(attribute.AttributeClass, always)) continue;

            var site = Location.Create(source.SyntaxTree, source.Span);
            var args = attribute.ConstructorArguments;
            if (args.Length != 3 || args[0].Value is not INamedTypeSymbol owner ||
                args[1].Value is not string name || args[2].Kind != TypedConstantKind.Array || args[2].IsNull)
            {
                result.Reject(site, "this declaration", "Specify the declaring type, method name and parameter types");
                continue;
            }

            var target = owner + "." + name;
            var types = args[2].Values;
            var matches = owner.GetMembers(name).OfType<IMethodSymbol>()
                .Where(m => Eligible(compilation, m) && Matches(m, types)).Take(2).ToArray();
            if (matches.Length != 1)
            {
                result.Reject(site, target, "Specify one public static overload outside this assembly and the core library. " +
                    "List all by-value parameter types in declaration order");
                continue;
            }
            var method = matches[0];
            if (policy.Boundary(method))
            {
                result.Reject(site, target, "An explicit [Impure] boundary cannot be assumed pure");
                continue;
            }
            if (!groups.TryGetValue(method, out var declarations))
                groups.Add(method, declarations = new List<Declaration>());
            declarations.Add(new Declaration(attribute, site, when));
        }
        foreach (var pair in groups)
        {
            token.ThrowIfCancellationRequested();
            var declarations = pair.Value;
            if (declarations.Any(d => d.Has("ModuleVersionId")))
            {
                // A stale alternative must not leave the other alternatives
                // in force. The pin is identity metadata, not authentication.
                var id = ModuleId(compilation.GetMetadataReference(pair.Key.ContainingAssembly));
                if (id == System.Guid.Empty || pair.Key.ContainingAssembly.GetAttributes().Any(a =>
                    a.AttributeClass?.ToDisplayString() == "System.Runtime.CompilerServices.ReferenceAssemblyAttribute") ||
                    declarations.Any(d =>
                    d.Named("ModuleVersionId").Value is not string value ||
                    !System.Guid.TryParseExact(value, "D", out var expected) || expected != id))
                {
                    foreach (var d in declarations)
                        result.Reject(d.Site, pair.Key.ToDisplayString(), "Recheck the referenced DLL and specify its ModuleVersionId on every alternative");
                    continue;
                }
            }
            result.Bind(pair.Key, declarations);
        }
        return result;
    }

    private static System.Guid ModuleId(MetadataReference? reference)
    {
        if (reference is not PortableExecutableReference binary) return System.Guid.Empty;
        try
        {
            if (binary.GetMetadata() is AssemblyMetadata assembly && assembly.GetModules() is { Length: 1 } modules)
                return modules[0].GetModuleVersionId();
        }
        catch (System.BadImageFormatException) { }
        catch (System.IO.IOException) { }
        return System.Guid.Empty;
    }

    private static bool Eligible(Compilation compilation, IMethodSymbol m)
    {
        if (SymbolEqualityComparer.Default.Equals(m.ContainingAssembly, compilation.Assembly) ||
            SymbolEqualityComparer.Default.Equals(m.ContainingAssembly,
                compilation.GetSpecialType(SpecialType.System_Object).ContainingAssembly)) return false;
        for (var t = m.ContainingType; t != null; t = t.ContainingType)
            if (t.DeclaredAccessibility != Accessibility.Public || t.IsGenericType) return false;
        return m is { DeclaredAccessibility: Accessibility.Public, IsStatic: true, IsGenericMethod: false,
                MethodKind: MethodKind.Ordinary, IsVirtual: false, IsAbstract: false, IsVararg: false, RefKind: RefKind.None } &&
            Inspection.Scalar(m.ReturnType) &&
            m.Parameters.All(p => p.RefKind == RefKind.None && Inspection.Scalar(p.Type));
    }

    private static bool Matches(IMethodSymbol method, ImmutableArray<TypedConstant> types)
    {
        if (types.Length != method.Parameters.Length) return false;
        for (int i = 0; i < types.Length; i++)
            if (types[i].Value is not ITypeSymbol type ||
                !SymbolEqualityComparer.Default.Equals(method.Parameters[i].Type, type)) return false;
        return true;
    }

    private sealed class Declaration(AttributeData attribute, Location site, bool conditional)
    {
        public Location Site { get; } = site;
        public bool Conditional { get; } = conditional;
        public bool Has(string name) => attribute.NamedArguments.Any(p => p.Key == name);
        public TypedConstant Named(string name) => attribute.NamedArguments.FirstOrDefault(p => p.Key == name).Value;
    }

    // Each alternative is a complete set of conditions. A conflicting declaration
    // invalidates the whole group so declaration order cannot widen trust.
    private void Bind(IMethodSymbol method, List<Declaration> declarations)
    {
        var sites = declarations.Select(d => d.Site).ToImmutableArray();
        var target = method.ToDisplayString();
        void RejectGroup(string reason)
        {
            foreach (var site in sites) Reject(site, target, reason);
        }

        if (declarations.Any(d => !d.Conditional))
        {
            if (declarations.Count != 1)
                RejectGroup("Use either one AssumePure or distinct AssumePureWhen alternatives");
            else
                contracts.Add(method, new ExternalContract(target, sites, null, [], null, null));
            return;
        }

        IParameterSymbol? first = null, second = null;
        var values = new HashSet<object>();
        var pairs = ImmutableHashSet.CreateBuilder<(object, object)>();
        var display = new List<string>();
        foreach (var declaration in declarations)
        {
            var left = BindValue("WhenParameter", "Is");
            if (left == null) return;
            var (p, a) = left.Value;
            IParameterSymbol? q = null;
            TypedConstant b = default;
            if (declaration.Has("AndParameter") || declaration.Has("AndIs"))
            {
                var right = BindValue("AndParameter", "AndIs");
                if (right == null) return;
                (q, b) = right.Value;
                if (p.Ordinal == q.Ordinal)
                {
                    RejectGroup("WhenParameter and AndParameter must name two different parameters");
                    return;
                }
                // Written order may differ across attributes and named calls.
                if (p.Ordinal > q.Ordinal) (p, q, a, b) = (q, p, b, a);
            }
            if (first != null && (first.Ordinal != p.Ordinal || second?.Ordinal != q?.Ordinal))
            {
                RejectGroup("Use the same set of parameter names on every alternative");
                return;
            }
            (first, second) = (p, q);
            if (!(q == null ? values.Add(a.Value!) : pairs.Add((a.Value!, b.Value!))))
            {
                RejectGroup("Remove the duplicate condition");
                return;
            }
            display.Add(q == null ? a.ToCSharpString() :
                $"({p.Name} is {a.ToCSharpString()} and {q.Name} is {b.ToCSharpString()})");

            (IParameterSymbol, TypedConstant)? BindValue(string key, string valueName)
            {
                var name = declaration.Named(key).Value as string;
                var parameter = method.Parameters.FirstOrDefault(x => x.Name == name);
                if (parameter == null)
                {
                    RejectGroup($"Check {key} '{name}'. Use the declared parameter name");
                    return null;
                }
                var value = declaration.Named(valueName);
                // Equality alone cannot distinguish signed zero or NaN payloads.
                if (parameter.Type.SpecialType is SpecialType.System_Single or SpecialType.System_Double ||
                    value.Kind is not (TypedConstantKind.Primitive or TypedConstantKind.Enum) ||
                    value.Value == null || !SymbolEqualityComparer.Default.Equals(value.Type, parameter.Type))
                {
                    RejectGroup($"Set {valueName} to a non-null constant of type '{parameter.Type}' for '{name}'");
                    return null;
                }
                return (parameter, value);
            }
        }
        var condition = (second == null ? $"{first!.Name} is " : "") + string.Join(" or ", display);
        contracts.Add(method, new ExternalContract($"{target} when {condition}", sites, first,
            values.ToImmutableArray(), second, second == null ? null : pairs.ToImmutable()));
    }
}

internal sealed class ExternalContract(string description, ImmutableArray<Location> declarations,
    IParameterSymbol? first, ImmutableArray<object> allowed,
    IParameterSymbol? second, ImmutableHashSet<(object, object)>? pairs)
{
    public string Description { get; } = description;
    public ImmutableArray<Location> Declarations { get; } = declarations;

    public CallContract Resolve(IInvocationOperation call, System.Func<IParameterReferenceOperation, bool> stable)
    {
        if (first == null) return CallContract.AssumePure();
        var a = Argument(first);
        bool proven = a != null && (second == null ? Guards.IsOneOf(a, allowed) :
            Argument(second) is { } b && Guards.IsAllowedPair(call, a, b, pairs!));
        return CallContract.AssumePureWhen(proven, "could not establish the condition for " + Description);

        IOperation? Argument(IParameterSymbol parameter)
        {
            var value = call.Arguments.FirstOrDefault(x => x.Parameter?.Ordinal == parameter.Ordinal)?.Value;
            return value is IParameterReferenceOperation reference && !stable(reference) ? null : value;
        }
    }
}
