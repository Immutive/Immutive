using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

[Generator]
public sealed class BindPreview : IIncrementalGenerator
{
    public void Initialize(IncrementalGeneratorInitializationContext context) =>
        context.RegisterSourceOutput(context.CompilationProvider, (output, compilation) =>
        {
            var tree = compilation.SyntaxTrees.Single(t => Path.GetFileName(t.FilePath) == "Editor.cs");
            var model = compilation.GetSemanticModel(tree);
            var sites = tree.GetRoot().DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Where(c => model.GetSymbolInfo(c).Symbol is IMethodSymbol m &&
                            m.ToDisplayString() == "FactorySimulator.Factory.Calculate(FactorySimulator.Draft)")
                .Select(c => model.GetInterceptableLocation(c)!.GetInterceptsLocationAttributeSyntax());
            output.AddSource("Preview.g.cs", $$"""
                namespace System.Runtime.CompilerServices
                {
                    [System.AttributeUsage(System.AttributeTargets.Method, AllowMultiple=true)]
                    file sealed class InterceptsLocationAttribute(int version, string data) : System.Attribute
                    {
                        public int Version => version;
                        public string Data => data;
                    }
                }
                namespace FactoryTrial
                {
                    using FactorySimulator;
                    internal static class Hook
                    {
                        {{string.Join("\n", sites)}}
                        internal static Result Invoke(Draft valid) => Preview.Route(valid);
                    }
                }
                """);
        });
}
