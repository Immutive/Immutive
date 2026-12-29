using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Immutive.Invariants.Generator;
using System.Diagnostics;
using System.Reflection;
using System.Text;

// The oracle evaluates C# on the entire test domain. It never uses interval arithmetic.
var cases = new List<(string Source, bool Impossible)>();
var limits = new[] { (-2,-2), (-2,0), (0,0), (0,2), (1,2), (2,2) };
foreach (var (op, f) in new (string, Func<int,int,bool>)[] {
    ("<", (x,y)=>x<y), ("<=", (x,y)=>x<=y), (">", (x,y)=>x>y),
    (">=", (x,y)=>x>=y), ("==", (x,y)=>x==y), ("!=", (x,y)=>x!=y) })
foreach (var (lo,hi) in limits)
foreach (var (a,b) in limits)
{
    var accepts = (from x in Enumerable.Range(lo,hi-lo+1)
                   from y in Enumerable.Range(a,b-a+1) select f(x,y)).Any(ok => ok);
    cases.Add(($$"""
        [Range({{a}}, {{b}})] public int Available { get; }
        [Range({{lo}}, {{hi}})] public int Requested { get; }
        [Invariant(nameof(Requested), nameof(Available))]
        static bool Fits(int second, int first) => second {{op}} first;
        """, !accepts));
}
void Single(string expr, bool expected, string type = "int") => cases.Add(($$"""
    [Range(1,64)] public {{type}} Slots { get; }
    [Invariant(nameof(Slots))] static bool Fits({{type}} count) => {{expr}};
    """,expected));
Single("count > 64",true);
Single("65 <= count",true);
Single("count <= 64",false);
Single("count == 64",false);
Single("count == 0",true);
Single("count > 100 || count == 1",false);
Single("count + 10 > 70",false);
Single("count < 0",false,"int?"); // intentionally outside the supported subset
Single("count < 0L",false);
Single("Math.Abs(count) == 0",false);
Single("count > int.MaxValue",true);
Single("int.MinValue > count",true);
var src = new StringBuilder("using System; using System.ComponentModel.DataAnnotations; using Immutive.Invariants;\n");
for(int i=0;i<cases.Count;i++)
    src.AppendLine($"[GenerateInvariantFactory] public sealed partial class M{i} {{\n{cases[i].Source}\n}}");
var refs = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
    .Select(path=>MetadataReference.CreateFromFile(path));
var c = CSharpCompilation.Create("Samples", [CSharpSyntaxTree.ParseText(src.ToString())], refs,
    new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
var clock=Stopwatch.StartNew();
var driver=CSharpGeneratorDriver.Create(new Factory()).RunGeneratorsAndUpdateCompilation(c, out var generated, out var diagnostics);
clock.Stop();
var errors=generated.GetDiagnostics().Concat(diagnostics).Where(x=>x.Severity==DiagnosticSeverity.Error).ToArray();
if(errors.Length!=0) throw new Exception(errors[0].ToString());
var found=diagnostics.Where(d=>d.Id=="INV004").ToArray();
var reported = found.Select(d => d.Location.SourceTree!.GetRoot().FindToken(d.Location.SourceSpan.Start).Parent!
    .AncestorsAndSelf().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.ClassDeclarationSyntax>().First().Identifier.ValueText).ToArray();
int missed=0, unexpected=0;
for(int i=0;i<cases.Count;i++)
{
    int count=reported.Count(n=>n=="M"+i);
    if(cases[i].Impossible && count==0) missed++;
    if((!cases[i].Impossible && count!=0)||count>1) unexpected++;
}
Console.WriteLine($"cases={cases.Count}, expected={cases.Count(c=>c.Impossible)}, found={found.Length}, missed={missed}, unexpected={unexpected}");
Console.WriteLine($"generator (one cold run, ms)={clock.Elapsed.TotalMilliseconds:F1}");
if(found.Length>0)Console.WriteLine(found[0].GetMessage());
if (unexpected!=0 || missed!=0 || found.Any(x=>x.Severity!=DiagnosticSeverity.Info)) return 1;
return 0;
