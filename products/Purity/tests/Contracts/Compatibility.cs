using System.Reflection;
using Immutive.Purity;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

internal static class Compatibility
{
    // Review changes to this candidate baseline before updating the expected
    // values. Compare the emitted attributes a consumer actually compiles.
    public static void Run(PortableExecutableReference[] framework)
    {
        var analyzer = typeof(PurityAnalyzer).Assembly;
        if (analyzer.GetReferencedAssemblies().Any(r => r.Name!.Contains("Workspaces", StringComparison.Ordinal)))
            throw new Exception("The compiler analyzer must load independently of Workspaces.");

        var rules = new PurityAnalyzer().SupportedDiagnostics.OrderBy(d => d.Id, StringComparer.Ordinal).ToArray();
        string[] expected = ["PURE001 Warning", "PURE002 Info", "PURE003 Warning",
            "PURE004 Warning", "PURE005 Info", "PURE006 Error"];
        if (rules.Any(d => !d.IsEnabledByDefault || d.Category != "Purity") ||
            !rules.Select(d => $"{d.Id} {d.DefaultSeverity}").SequenceEqual(expected))
            throw new Exception("Purity diagnostic contract changed: " +
                string.Join(", ", rules.Select(d => $"{d.Id} {d.Category} {d.DefaultSeverity} {d.IsEnabledByDefault}")));

        var source = CSharpCompilation.Create("MarkerConsumer", references: framework,
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        CSharpGeneratorDriver.Create(new MarkerGenerator()).RunGeneratorsAndUpdateCompilation(
            source, out var consumer, out var failures);
        using var stream = new MemoryStream();
        var result = consumer.Emit(stream);
        if (!failures.IsEmpty || !result.Success)
            throw new Exception(string.Join("\n", failures.Concat(result.Diagnostics)));
        var assembly = Assembly.Load(stream.ToArray());
        const AttributeTargets member = AttributeTargets.Class | AttributeTargets.Struct | AttributeTargets.Method |
            AttributeTargets.Constructor | AttributeTargets.Property;
        const string trust = "System.Type declaringType, System.String methodName, params System.Type[] parameterTypes";
        Check("Pure", member);
        Check("Impure", member);
        Check("PureByDefault", AttributeTargets.Assembly);
        Check("AssumePure", AttributeTargets.Assembly, trust, "System.String ModuleVersionId");
        Check("AssumePureWhen", AttributeTargets.Assembly, trust, "System.String ModuleVersionId",
            "System.String WhenParameter", "System.Object Is", "System.String AndParameter", "System.Object AndIs");
        if (assembly.GetTypes().Count(t => t.Namespace == "Immutive.Purity" && t.IsSubclassOf(typeof(Attribute))) != 5)
            throw new Exception("Unexpected generated Purity marker.");
        Console.WriteLine("PASS Purity compatibility (5 generated markers, 6 diagnostic descriptors, analyzer dependencies)");

        void Check(string name, AttributeTargets targets, string constructor = "", params string[] properties)
        {
            var type = assembly.GetType($"Immutive.Purity.{name}Attribute", throwOnError: true)!;
            var usage = type.GetCustomAttribute<AttributeUsageAttribute>(inherit: false);
            if (!type.IsNotPublic || !type.IsSealed || type.BaseType != typeof(Attribute) ||
                usage?.ValidOn != targets || usage.AllowMultiple != (constructor == trust) ||
                usage.Inherited != (targets == AttributeTargets.Assembly))
                throw new Exception($"Marker {name} visibility, inheritance, multiplicity or targets changed.");
            var parameters = type.GetConstructors().Single().GetParameters();
            var signature = string.Join(", ", parameters.Select(p =>
                (p.IsDefined(typeof(ParamArrayAttribute)) ? "params " : "") + p.ParameterType + " " + p.Name));
            if (signature != constructor || parameters.Any(p => p.IsOptional))
                throw new Exception($"Unexpected constructor for {name}({signature}).");
            var actual = type.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);
            if (actual.Any(p => p.GetMethod?.IsPublic != true || p.SetMethod?.IsPublic != true) ||
                !actual.Select(p => $"{p.PropertyType} {p.Name}").Order(StringComparer.Ordinal)
                    .SequenceEqual(properties.Order(StringComparer.Ordinal)))
                throw new Exception($"Marker {name} named arguments changed.");
        }
    }
}
