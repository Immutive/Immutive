using System.Collections.Immutable;
using System.Diagnostics;
using System.Text.Json;
using Immutive.Purity;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
var refs = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
    .Where(p => Path.GetFileName(p) is "System.Private.CoreLib.dll" or "System.Runtime.dll" or "System.Diagnostics.Tools.dll" or "System.ComponentModel.Primitives.dll")
    .Select(p => MetadataReference.CreateFromFile(p));
var src = """
    using System.CodeDom.Compiler;
    using Immutive.Purity;
    [assembly: PureByDefault]
    [GeneratedCode("test","1")]
    class Outer
    {
        public static int Hidden() => System.Environment.TickCount;
        [Pure] public static int Explicit() => System.Environment.TickCount;
    }
    class Another
    {
        [GeneratedCode("test","1")]
        public static int Hidden() => System.Environment.TickCount;
        public static int Shown() => System.Environment.TickCount;
    #line hidden
        public static int LineHidden() => System.Environment.TickCount;
    #line default
        public static int LineDefault() => System.Environment.TickCount;
    }
    """;
foreach(var path in new[]{"Example.cs","Example.g.cs"})
{
    var tree=CSharpSyntaxTree.ParseText(src,path:path);
    var input=CSharpCompilation.Create("Ex",[tree],refs,new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
    CSharpGeneratorDriver.Create(new MarkerGenerator()).RunGeneratorsAndUpdateCompilation(input, out var output,out _);
    Console.WriteLine($"{path}: compiler {string.Join(",",output.GetDiagnostics().AsEnumerable())}");
    var model = output.GetSemanticModel(tree);
    var spot = new TextSpan(src.IndexOf("System.Environment.TickCount;",src.IndexOf("Shown()", StringComparison.Ordinal),StringComparison.Ordinal),6);
    var analysis = output.WithAnalyzers(ImmutableArray.Create<DiagnosticAnalyzer>(new PurityAnalyzer()));
    foreach(var set in new[]{await analysis.GetAnalyzerSemanticDiagnosticsAsync(model,spot,CancellationToken.None),await analysis.GetAnalyzerSemanticDiagnosticsAsync(model,null,CancellationToken.None),await analysis.GetAnalyzerDiagnosticsAsync()})
        Console.WriteLine(string.Join(", ",set.OrderBy(d=>d.Location.SourceSpan.Start).Select(d=>d.Id+" "+d.GetMessage().Split(' ')[0])));
}
