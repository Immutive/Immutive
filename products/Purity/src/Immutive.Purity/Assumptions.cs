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

    private Assumptions() { }

    public bool IsEmpty => contracts.Count == 0;
    public Diagnostic? ErrorAt(SyntaxNode node) =>
        errors.TryGetValue((node.SyntaxTree, node.Span), out var diagnostic) ? diagnostic : null;

    public ExternalContract? For(IMethodSymbol method) =>
        contracts.TryGetValue(method, out var contract) ? contract : null;

    private void Reject(Location site, string target, string reason) =>
        errors[(site.SourceTree!, site.SourceSpan)] =
            Diagnostic.Create(PurityAnalyzer.InvalidAssumption, site, target, reason);

    public static Assumptions Read(Compilation compilation, CancellationToken token)
    {
        var result = new Assumptions();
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
            if (!groups.TryGetValue(method, out var declarations))
                groups.Add(method, declarations = new List<Declaration>());
            declarations.Add(new Declaration(attribute, site, when));
        }
        foreach (var pair in groups)
        {
            token.ThrowIfCancellationRequested();
            result.Bind(pair.Key, pair.Value);
        }
        return result;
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
        public TypedConstant Named(string name) => attribute.NamedArguments.FirstOrDefault(p => p.Key == name).Value;
    }

    // Alternatives are a union on one parameter. A conflicting declaration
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
                RejectGroup("Use either one AssumePure or distinct AssumePureWhen values for one parameter");
            else
                contracts.Add(method, new ExternalContract(target, sites, null, []));
            return;
        }

        IParameterSymbol? parameter = null;
        var seen = new HashSet<object>();
        var display = new List<string>();
        foreach (var declaration in declarations)
        {
            var name = declaration.Named("WhenParameter").Value as string;
            var bound = method.Parameters.FirstOrDefault(p => p.Name == name);
            if (bound == null || parameter != null && bound.Ordinal != parameter.Ordinal)
            {
                RejectGroup($"Check WhenParameter '{name}'. Use the same declared parameter name on every alternative");
                return;
            }
            parameter = bound;
            var value = declaration.Named("Is");
            if (value.Kind is not (TypedConstantKind.Primitive or TypedConstantKind.Enum) ||
                value.Value == null || !SymbolEqualityComparer.Default.Equals(value.Type, parameter.Type))
            {
                RejectGroup($"Set Is to a non-null constant of type '{parameter.Type}' for '{name}'");
                return;
            }
            if (!seen.Add(value.Value))
            {
                RejectGroup($"Remove the duplicate value for '{name}'");
                return;
            }
            display.Add(value.ToCSharpString());
        }
        contracts.Add(method, new ExternalContract(
            $"{target} when {parameter!.Name} is {string.Join(" or ", display)}", sites, parameter, seen.ToImmutableArray()));
    }
}

internal sealed class ExternalContract(string description, ImmutableArray<Location> declarations,
    IParameterSymbol? parameter, ImmutableArray<object> allowed)
{
    public string Description { get; } = description;
    public ImmutableArray<Location> Declarations { get; } = declarations;

    public CallContract Resolve(IInvocationOperation call, System.Func<IParameterReferenceOperation, bool> stable)
    {
        if (parameter == null) return CallContract.AssumePure();
        var argument = call.Arguments.FirstOrDefault(a => a.Parameter?.Ordinal == parameter.Ordinal);
        return CallContract.AssumePureWhen(argument != null && Guards.IsOneOf(argument.Value, allowed) &&
            (argument.Value is not IParameterReferenceOperation reference || stable(reference)),
            "could not establish the condition for " + Description);
    }
}
