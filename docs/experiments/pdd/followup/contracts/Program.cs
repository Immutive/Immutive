using System.Reflection;
using System.Text.Json;
using Immutive.Invariants;
using Immutive.Invariants.Generator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

// Only the local, reviewed fixtures are compiled. No project evaluation or user assemblies.
var options = new CSharpParseOptions(LanguageVersion.CSharp14);
var seed = File.ReadAllText("Models.cs");
string[] variants =
[
    seed,
    seed.Replace("n <= limit", "n < limit").Replace("x >= y", "x > y"),
    seed.Replace("n <= limit", "n > 64"),
    seed.Replace("n <= limit", "n <= limit || n == 2"),
    seed.Replace("n <= limit", "Math.Abs(n) <= limit").Replace("using Immutive", "using System; using Immutive"),
    seed.Replace("unchecked(n + 1)", "checked(n + 1)"),
    seed.Replace("n <= limit", "n <= limit && n >= 1")
];
var trees = variants.Select((s,i) => CSharpSyntaxTree.ParseText("namespace V"+i+";\n"+s,options)).ToList();
if(args is ["replay", var path]) trees.Add(CSharpSyntaxTree.ParseText(File.ReadAllText(path),options));
var refs = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
    .Select(path => MetadataReference.CreateFromFile(path));
var compilation = CSharpCompilation.Create("CheckedFixtures",trees,refs,
    new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
CSharpGeneratorDriver.Create([new Factory().AsSourceGenerator()],parseOptions:options)
    .RunGeneratorsAndUpdateCompilation(compilation, out var generated, out var diagnostics);
var failures = generated.GetDiagnostics().Concat(diagnostics).Where(d=>d.Severity==DiagnosticSeverity.Error).ToArray();
if(failures.Length!=0)throw new Exception(string.Join("\n",failures.Select(d=>d.ToString()).Take(4)));
if(args is ["replay", _])
{
    using var stream = new MemoryStream();
    var emit=generated.Emit(stream);
    if(!emit.Success)throw new Exception(emit.Diagnostics.First().ToString());
    Assembly.Load(stream.ToArray()).GetType("Replay")!.GetMethod("Run")!.Invoke(null,null);
    return;
}
var output=new Dictionary<string,object>();
foreach(var tree in trees)
{
    var semantic = generated.GetSemanticModel(tree);
    foreach(var node in tree.GetRoot().DescendantNodes().OfType<ClassDeclarationSyntax>())
    {
        var type=semantic.GetDeclaredSymbol(node)!;
        try { output[type.ToDisplayString()] = Read(type,semantic); }
        catch(NotSupportedException ex) { output[type.ToDisplayString()] = new {unsupported=ex.Message}; }
    }
}
Console.WriteLine(JsonSerializer.Serialize(output));

static object Read(INamedTypeSymbol model, SemanticModel semantic)
{
    var axes=new Dictionary<string,string>();
    var rules=new Dictionary<string,object>();
    var updates=new Dictionary<string,object>();
    foreach(var p in model.GetMembers().OfType<IPropertySymbol>().Where(p=>!p.IsStatic).OrderBy(p=>p.Locations[0].SourceSpan.Start))
    {
        axes.Add(p.Name,p.Type.SpecialType switch {
            SpecialType.System_Int32=>"int", SpecialType.System_Boolean=>"bool",
            _=>throw new NotSupportedException("type") });
        foreach(var a in p.GetAttributes())
        {
            if(a.AttributeClass?.ToDisplayString()!="System.ComponentModel.DataAnnotations.RangeAttribute" ||
                a.NamedArguments.Length!=0 || a.ConstructorArguments is not [{Value:int lo},{Value:int hi}])
                throw new NotSupportedException("attribute");
            rules.Add(p.Name+".min",new object[]{"GreaterThanOrEqual",p.Name,lo});
            rules.Add(p.Name+".max",new object[]{"LessThanOrEqual",p.Name,hi});
        }
    }
    foreach(var method in model.GetMembers().OfType<IMethodSymbol>())
    {
        if(method.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax() is not MethodDeclarationSyntax syntax ||
            syntax.SyntaxTree!=semantic.SyntaxTree) continue;
        if(!method.IsStatic || syntax.ExpressionBody is not { } body)throw new NotSupportedException("method");
        var op=semantic.GetOperation(body.Expression is CheckedExpressionSyntax c ? c.Expression : body.Expression);
        if(method.GetAttributes() is [var a] &&
            a.AttributeClass?.ToDisplayString()==typeof(InvariantAttribute).FullName &&
            a.ConstructorArguments is [{Kind:TypedConstantKind.Array} names])
            rules.Add(method.Name, Translate(op, names.Values.Select(v=>(string)v.Value!).ToArray()));
        else if(method.GetAttributes().Length==0 && method.Parameters is [{Type.SpecialType:SpecialType.System_Int32}] &&
            method.ReturnType.SpecialType==SpecialType.System_Int32)
            updates.Add(method.Name, Translate(op, ["$input"]));
        else throw new NotSupportedException("rule");
    }
    return new {axes,rules,updates};
}

static object Translate(IOperation? op,string[] names)
{
    if(op?.Type?.SpecialType is not (SpecialType.System_Int32 or SpecialType.System_Boolean))
        throw new NotSupportedException("operand");
    return op switch {
        IParameterReferenceOperation p => names[p.Parameter.Ordinal],
        ILiteralOperation {ConstantValue.Value:int or bool} l=>l.ConstantValue.Value!,
        IUnaryOperation {OperatorKind:UnaryOperatorKind.Not, OperatorMethod:null} u =>
            new object[]{"Not",Translate(u.Operand,names)},
        IBinaryOperation {IsLifted:false,OperatorMethod:null} b when
            b.OperatorKind is BinaryOperatorKind.Equals or BinaryOperatorKind.NotEquals or
            BinaryOperatorKind.LessThan or BinaryOperatorKind.LessThanOrEqual or BinaryOperatorKind.GreaterThan or
            BinaryOperatorKind.GreaterThanOrEqual or BinaryOperatorKind.ConditionalAnd or BinaryOperatorKind.ConditionalOr ||
            (!b.IsChecked && b.OperatorKind==BinaryOperatorKind.Add) =>
            new object[]{b.OperatorKind.ToString(),Translate(b.LeftOperand,names),Translate(b.RightOperand,names)},
        _=>throw new NotSupportedException(op.Syntax.ToString()) };
}
