using System.Diagnostics;
using System.Reflection;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Immutive.Purity;

if (args.Length<2) throw new ArgumentException("Lab inputs out [--bench [--verify]|--measure|--scale|--boundaries] [Ledger Nop Smart Lean Noda]");
string input=Path.GetFullPath(args[0]), output=Path.GetFullPath(args[1]);
Directory.CreateDirectory(output);
var references=((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
    .Where(f=>Path.GetDirectoryName(f)==Path.GetDirectoryName(typeof(int).Assembly.Location))
    .Select(f=>MetadataReference.CreateFromFile(f)).ToArray();
if(args.Contains("--boundaries")) { Boundaries.Run(references); return; }
if(args.Contains("--scale")) { Scale.Run(references); return; }
string[] picked=args.Skip(2).Where(a=>!a.StartsWith('-')).ToArray();
foreach (string name in picked.Length>0 ? picked : new[]{"Smart","Lean","Nop","Ledger","Noda"})
{
    Console.WriteLine(name);
    string[] variants = args.Contains("--quick") ? ["plain","all"] : ["plain","all","table","select"];
    string Artifact(string mode,string ext)=>Path.Combine(output,name+"-"+mode+"."+ext);
    if (args.Contains("--measure"))
    {
        Measure(variants.Select(mode=>new Sample(File.ReadAllBytes(Artifact(mode,"dll")),"",0).Entry()).ToArray());
        continue;
    }
    bool noda=name=="Noda";
    string root=Path.Combine(input,name);
    var files=Directory.GetFiles(root,"*.cs",SearchOption.AllDirectories).Order(StringComparer.Ordinal)
        .Select(f=>(path:Path.GetRelativePath(root,f),text:File.ReadAllText(f))).ToArray();
    if (files.Length==0) throw new InvalidOperationException("No sources");
    var globals = (name is "Smart" or "Nop" or "Control")
        ? "global using System; global using System.Linq; global using System.Collections.Generic; global using System.Threading.Tasks; global using System.IO; global using System.Threading;" : "";
    // This slice of LEAN refers to a message factory only on Enum<T>'s error path.
    // Do not simulate its result or run that member. Keep it in the denominator.
    if (name=="Lean") globals="namespace QuantConnect { static class Messages { internal static class Parse { public static string ValueIsNotParseable(string text,System.Type type)=>throw new System.NotSupportedException(); } } }";
    string probe=Path.Combine("Lab","Cases",name+".txt");
    var options=new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,
        nullableContextOptions:noda?NullableContextOptions.Enable:NullableContextOptions.Disable,
        optimizationLevel:OptimizationLevel.Release,checkOverflow:noda,deterministic:true);
    Sample Build(string mode,bool externalOnly=false,bool trace=false)
    {
        var defines=new List<string>{"NET","NETCOREAPP","NET10_0","NET5_0_OR_GREATER","NET6_0_OR_GREATER","NET7_0_OR_GREATER","NET8_0_OR_GREATER","NET9_0_OR_GREATER","NET10_0_OR_GREATER"};
        if(mode=="strict")defines.Add("FIELD_STRICT");
        if(mode=="select")defines.Add("FIELD_SELECT");
        if(mode=="table")defines.Add("FIELD_TABLE");
        if(mode!="strict")defines.Add("FIELD_SNAPSHOT");
        if(trace)defines.Add("FIELD_TRACE");
        var parse=new CSharpParseOptions(LanguageVersion.CSharp14,preprocessorSymbols:defines)
            .WithFeatures(new Dictionary<string,string>{{"InterceptorsNamespaces","AutoField"}});
        SyntaxTree Tree(string text,string path)=>CSharpSyntaxTree.ParseText(text,parse,path,Encoding.UTF8);
        var trees=files.Select(f=>Tree(f.text,f.path)).Append(Tree(globals,"Imports.cs")).ToList();
        if(!externalOnly) trees.Add(Tree(File.ReadAllText("Lab/Cases/Harness.txt")+File.ReadAllText(probe),"Probe.cs"));
        Compilation source=CSharpCompilation.Create("Work"+name,trees,references,options);
        var raw=source;
        var gens = new List<ISourceGenerator>();
        if(mode!="plain")gens.Add(new MarkerGenerator().AsSourceGenerator());
        if(mode!="plain" && mode!="screen")gens.Add(new Optimize().AsSourceGenerator());
        var driver=CSharpGeneratorDriver.Create(gens,parseOptions:parse)
            .RunGeneratorsAndUpdateCompilation(source,out source,out var errors);
        if(errors.Length>0)throw new Exception(string.Join("\n",errors));
        var generated=driver.GetRunResult().GeneratedTrees;
        string code=string.Join("\n",generated.Where(t=>t.FilePath.EndsWith("Calls.g.cs")).Select(t=>t.ToString()));
        using var stream=new MemoryStream();
        var result=source.Emit(stream);
        if(!result.Success)
        {
            File.WriteAllText(Path.Combine(output,"failure.cs"),code);
            throw new Exception(string.Join("\n",result.Diagnostics.Where(d=>d.Severity==DiagnosticSeverity.Error).Take(10)));
        }
        if(mode=="screen")
        {
            var check=new Screen(source,default);
            var sites=Optimize.Sites(source);
            var decisions=new List<(Decision d,int sites)>();
            using var writer=File.CreateText(Path.Combine(output,name+".tsv"));
            writer.WriteLine("file\tline\tmethod\tpurity\tpolicy\tcalls\tkey");
            foreach(var tree in trees.Take(files.Length))
            {
                var model=source.GetSemanticModel(tree);
                foreach(var decl in tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>())
                {
                    if(decl.Body==null && decl.ExpressionBody==null) continue;
                    var symbol=model.GetDeclaredSymbol(decl);
                    if(symbol==null || symbol.MethodKind!=MethodKind.Ordinary)continue;
                    var d=check.Check(symbol,model);
                    int calls=sites.GetValueOrDefault(symbol)?.Count??0;
                    decisions.Add((d,calls));
                    writer.WriteLine($"{tree.FilePath}\t{decl.GetLocation().GetLineSpan().StartLinePosition.Line+1}\t{symbol}\t{d.Purity}\t{d.Mode}\t{calls}\t{string.Join(",",d.Keys.Select(k=>k.Code))}");
                }
            }
            Console.WriteLine($"files={files.Length} methods={decisions.Count} eligible={decisions.Count(p=>p.d.Available)} internally-called={decisions.Count(p=>p.d.Available&&p.sites>0)} {string.Join(" ",decisions.GroupBy(p=>p.d.Purity).Select(g=>g.Key+"="+g.Count()))}");
        }
        return new Sample(stream.ToArray(),code,generated.Sum(t=>Encoding.UTF8.GetByteCount(t.ToString())));
    }
    if(!args.Contains("--bench"))
    {
        Build("screen",true);
        var s=Build("all",true);
        Console.WriteLine($"unchanged sources: intercepts={s.Sites} generated={s.Total}B wrappers={s.Bytes}B dll={s.Pe.Length}");
        File.WriteAllText(Path.Combine(output,name+".generated.cs.txt"),s.Code);
        continue;
    }
    var built=variants.Select(v=>(mode:v,run:Build(v))).ToArray();
    string? reference=null;
    foreach(var (mode,run) in built)
    {
        var test=mode=="plain" ? run : Build(mode,false,true);
        var checker=test.Entry();
        string proof=checker(-1);
        if((reference??=proof)!=proof)throw new Exception("Different answers "+mode);
        Console.WriteLine($"{mode}: intercepts={run.Sites}, wrapper={run.Bytes}B, generated={run.Total}B, dll={run.Pe.Length}B, checks={proof.Split('|')[0]}");
        var hits=checker(-2);
        Console.WriteLine(hits);
        File.WriteAllText(Artifact(mode,"hits"),hits);
        File.WriteAllBytes(Artifact(mode,"dll"),run.Pe);
        File.WriteAllText(Path.Combine(output,name+"-"+mode+".cs.txt"),run.Code);
    }
    // Delay all timed samples until code generation and trace runs are complete.
    var invoke=built.Select(p=>p.run.Entry()).ToArray();
    foreach(var call in invoke)
        if (call(-1)!=reference) throw new Exception("Timed code differs from trace");
    if(args.Contains("--verify")) continue;
    Measure(invoke);

    void Measure(Func<int,string>[] calls)
    {
        var proof=calls[0](-1);
        foreach (var call in calls)
            if (call(-1)!=proof) throw new Exception("Different answers before timing");
        // Rotate the starting variant across eight blocks to reduce machine drift.
        var samples=variants.Select(_=>new List<string[]>()).ToArray();
        for (int round=0;round<8;round++)
        for (int pos=0;pos<calls.Length;pos++)
        {
            int index=(round+pos)%calls.Length;
            samples[index].Add(calls[index](0).Split('\n', StringSplitOptions.RemoveEmptyEntries));
        }
        for (int index=0;index<variants.Length;index++)
        {
            var runs=samples[index];
            using var csv=File.CreateText(Artifact(variants[index],"csv"));
            csv.WriteLine(runs[0][0]);
            for (int row=1;row<runs[0].Length;row++)
            {
                var cells=runs.Select(r=>r[row].TrimEnd().Split(',')).ToArray();
                string Quantile(int column,int rank=4)
                {
                    var ci=System.Globalization.CultureInfo.InvariantCulture;
                    var sorted=cells.Select(c=>double.Parse(c[column],ci)).Order().ToArray();
                    return ((sorted[rank-1]+sorted[rank])/2).ToString("0.##",ci);
                }
                csv.WriteLine(string.Join(",",cells[0][0],Quantile(1),Quantile(1,2),Quantile(1,6),
                    Quantile(4),Quantile(5),Quantile(6),Quantile(7),Quantile(8),Quantile(9)));
            }
        }
    }
}

sealed record Sample(byte[] Pe,string Code,int Total)
{
    internal int Bytes=>Encoding.UTF8.GetByteCount(Code);
    internal int Sites=>Code.Split("InterceptsLocationAttribute(",StringSplitOptions.None).Length-1-(Code.Length==0?0:1);
    internal Func<int,string> Entry()=>Assembly.Load(Pe).GetType("Probe")!.GetMethod("Run")!.CreateDelegate<Func<int,string>>();
}
