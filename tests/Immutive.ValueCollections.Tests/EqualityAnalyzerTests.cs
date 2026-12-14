using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Immutive.ValueCollections.Analyzers;
using Xunit;

namespace Immutive.ValueCollections.Tests;

public sealed class EqualityAnalyzerTests
{
    [Theory]
    [InlineData("IValueCollection<int>")]
    [InlineData("IValueSequence<int>")]
    [InlineData("IValueList<int>")]
    [InlineData("IValueStack<int>")]
    [InlineData("IValueQueue<int>")]
    [InlineData("IValueDeque<int>")]
    [InlineData("IValueSet<int>")]
    [InlineData("IValueDictionary<string,int>")]
    [InlineData("IValueOrderedDictionary<string,int>")]
    [InlineData("IValueMultiMap<string,int>")]
    [InlineData("IValuePriorityQueue<string,int>")]
    public async Task Interface_operators_are_reported(string type)
    {
        var source = $"static class C {{ static bool M({type}? a, {type}? b) => a == b || a != b; }}";
        var diagnostics = await Analyze(source);
        Assert.Equal(new[] {"==","!="}, diagnostics.Select(d=>d.Location.SourceTree!.GetText().ToString(d.Location.SourceSpan)));
        Assert.All(diagnostics,d=>{Assert.Equal("VC001",d.Id);Assert.Equal(DiagnosticSeverity.Warning,d.Severity);});
    }

    [Theory]
    [InlineData("static bool M(IValueList<int> a, object b) => a == b;")]
    [InlineData("static bool M(IValueList<int> a, IReadOnlyList<int> b) => a != b;")]
    [InlineData("static bool M(IValueList<int> a, IValueList<int> b) => (object)a == (object)b;")]
    [InlineData("static bool M<T>(T a,T b) where T:class,IValueList<int> => a == b;")]
    [InlineData("static bool M(ValueArray<int> a,IValueList<int> b) => a == b;")]
    public async Task Known_collection_through_conversion_or_constraint_is_reported(string method)
    {
        var diagnostic=Assert.Single(await Analyze("static class C { "+method+" }"));
        Assert.Equal("VC001",diagnostic.Id);
    }

    [Theory]
    [InlineData("static bool M(IValueList<int>? a) => a == null || null != a;")]
    [InlineData("static bool M(IValueList<int>? a) => a == default(IValueList<int>) || a is null;")]
    [InlineData("static bool M(ValueArray<int> a, ValueArray<int> b) => a == b || a != b;")]
    [InlineData("static bool M(IValueList<int>? a, IValueList<int>? b) => object.Equals(a,b) || object.ReferenceEquals(a,b);")]
    [InlineData("static bool M(IValueList<int> a,IValueList<int> b) => EqualityComparer<IValueList<int>>.Default.Equals(a,b);")]
    [InlineData("static bool M(IReadOnlyList<int> a, IReadOnlyList<int> b) => a == b;")]
    [InlineData("static bool M(object a, object b) => a != b;")]
    [InlineData("static bool M(int a, int b) => a == b;")]
    [InlineData("static bool M<T>(T a,T b) where T:class => a == b;")]
    public async Task Valid_comparisons_are_not_reported(string method)
        => Assert.Empty(await Analyze("static class C { "+method+" }"));

    [Fact]
    public async Task Custom_interface_inheriting_value_collection_is_detected()
    {
        var source = "interface ICustom : IValueList<int> {} static class C { static bool M(ICustom a,ICustom b) => a==b; }";
        Assert.Equal("VC001",Assert.Single(await Analyze(source)).Id);
    }

    [Fact]
    public async Task Record_generated_value_equality_is_not_reported()
        => Assert.Empty(await Analyze("record Snapshot(IValueList<int> Values); static class C { static bool M(Snapshot a,Snapshot b) => a==b; }"));

    private static async Task<Diagnostic[]> Analyze(string source)
    {
        var tree=CSharpSyntaxTree.ParseText("using System; using System.Collections.Generic; using Immutive.ValueCollections;\n"+source,
            new CSharpParseOptions(LanguageVersion.Preview));
        var refs=((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Append(typeof(IValueList<int>).Assembly.Location).Distinct()
            .Select(path=>MetadataReference.CreateFromFile(path));
        var compilation=CSharpCompilation.Create("EqualityAnalyzerContract",[tree],refs,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,nullableContextOptions:NullableContextOptions.Enable));
        Assert.DoesNotContain(compilation.GetDiagnostics(),d=>d.Severity==DiagnosticSeverity.Error);
        var diagnostics=await compilation.WithAnalyzers(ImmutableArray.Create<DiagnosticAnalyzer>(new ValueCollectionEqualityAnalyzer()))
            .GetAnalyzerDiagnosticsAsync();
        return diagnostics.OrderBy(d=>d.Location.SourceSpan.Start).ToArray();
    }
}
