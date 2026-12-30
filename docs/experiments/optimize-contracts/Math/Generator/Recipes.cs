using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;
using System.Text;

// Only static partial classes in the global namespace participate in this spike.
// A pass-through still gets a callable method so measurements use the same interface.
[Generator]
public sealed class Recipes : IIncrementalGenerator
{
    public void Initialize(IncrementalGeneratorInitializationContext context) =>
        context.RegisterSourceOutput(context.CompilationProvider, Generate);

    private static void Generate(SourceProductionContext output, Compilation compilation)
    {
        foreach (var type in compilation.Assembly.GlobalNamespace.GetTypeMembers())
        {
            if (!type.IsStatic || type.IsGenericType || type.DeclaringSyntaxReferences is not [var decl] ||
                decl.GetSyntax() is not ClassDeclarationSyntax code || !code.Modifiers.Any(m => m.Text=="partial")) continue;
            var model=compilation.GetSemanticModel(code.SyntaxTree);
            var text=new StringBuilder($$"""
                static partial class @{{type.Name}}
                {
                    internal sealed class Auto
                    {
                        public int Admissions=0, Hits=0;
                        private bool VerifyArrays { get; }
                        public Auto(bool verifyArrays=false) => VerifyArrays=verifyArrays;

                """);
            foreach (var method in code.Members.OfType<MethodDeclarationSyntax>())
            {
                if (model.GetDeclaredSymbol(method) is not IMethodSymbol
                    { IsStatic:true, IsGenericMethod:false, Parameters.Length:3 } symbol ||
                    symbol.Parameters.Any(p=>p.RefKind!=RefKind.None) || symbol.ReturnsVoid) continue;
                var call=method.ExpressionBody is {} e ? model.GetOperation(e.Expression) as IInvocationOperation : null;
                string? recipe=Recognize(call,symbol,compilation);
                var name="@"+symbol.Name;
                string args=string.Join(", ",symbol.Parameters.Select((p,i)=>TypeName(p.Type)+" p"+i));
                string original="@"+type.Name+"."+name;
                var body=original+"(p0,p1,p2)";
                if (recipe!=null)
                {
                    string key="_"+symbol.Name+"_"+method.SpanStart;
                    if (recipe=="CheckedArray")
                    {
                        text.AppendLine($"        private LuPlan {key};");
                        body=$"VerifyArrays ? ({key}??=new()).Run(p0,p1,p2,{original},ref Admissions,ref Hits) : {body}";
                    }
                    else
                    {
                        text.AppendLine($"        private readonly {recipe} {key}=new();");
                        body=$"{key}.Run(p0,p1,p2,{original},ref Admissions,ref Hits)";
                    }
                }
                text.AppendLine($"        public {TypeName(symbol.ReturnType)} {name}({args}) => {body};");
            }
            output.AddSource(type.Name+".g.cs",text.AppendLine("    }\n}").ToString());
        }
    }

    private static string TypeName(ITypeSymbol t)=>t.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

    private static string? Recognize(IInvocationOperation? call, IMethodSymbol method, Compilation compilation)
    {
        // Routing to a nested session can otherwise skip type initialization or
        // method-level behavior (for example synchronized method entry).
        if (!method.ContainingType.StaticConstructors.IsEmpty ||
            !method.GetAttributes().IsEmpty || !method.ContainingType.GetAttributes().IsEmpty ||
            !method.GetReturnTypeAttributes().IsEmpty ||
            method.Parameters.Any(p=>!p.GetAttributes().IsEmpty)) return null;
        var p=method.Parameters;
        if (call?.Instance is not IInvocationOperation inner || call.Arguments.Length!=1 ||
            !Param(call.Arguments[0],2) || !inner.TargetMethod.IsStatic) return null;
        bool Snapshot(int i) => p[i].Type is INamedTypeSymbol t && t.ContainingAssembly.Name=="Immutive.ValueCollections" &&
            t.TypeArguments is [{SpecialType:SpecialType.System_Double}] &&
            Same(t.OriginalDefinition,compilation.GetTypeByMetadataName("Immutive.ValueCollections.ValueArray`1"));
        bool MathCall(IInvocationOperation op,string owner,string member)
        {
            var m=op.TargetMethod;
            return m.Name==member && m.ContainingAssembly.Identity is {Name:"MathNet.Numerics",Version:{ Major:5, Minor:0, Build:0, Revision:0 }} &&
                Same(m.ContainingType.OriginalDefinition,compilation.GetTypeByMetadataName("MathNet.Numerics."+owner));
        }
        if (!Same(method.ReturnType,call.Type)) return null;
        if (MathCall(call,"LinearAlgebra.Matrix`1","Solve") && MathCall(inner,"LinearAlgebra.Double.DenseMatrix","OfColumnMajor")
            && p[1].Type.SpecialType==SpecialType.System_Int32 &&
            Same(p[2].Type,compilation.GetTypeByMetadataName("MathNet.Numerics.LinearAlgebra.Double.DenseVector")) &&
            inner.Arguments is [var r,var c,var data] && Param(r,1) && Param(c,1,1) && Param(data,0,2))
            return Snapshot(0) ? "LuPlan" :
                p[0].Type is IArrayTypeSymbol { IsSZArray:true, ElementType.SpecialType:SpecialType.System_Double }
                    ? "CheckedArray" : null;
        if (MathCall(call,"Interpolation.LinearSpline","Interpolate") &&
            MathCall(inner,"Interpolation.LinearSpline","InterpolateSorted") &&
            Snapshot(0) && Snapshot(1) && p[2].Type.SpecialType==SpecialType.System_Double &&
            inner.Arguments is [var x,var y] && Copy(x,0) && Copy(y,1))
            return "SplinePlan";
        return null;

        bool Param(IArgumentOperation a,int i,int position=0) => a.Parameter?.Ordinal==position &&
            Unwrap(a.Value) is IParameterReferenceOperation v && Same(v.Parameter,p[i]);
        bool Copy(IArgumentOperation a,int i) => a.Parameter?.Ordinal==i && a.Value is IInvocationOperation
            {TargetMethod.Name:"ToArray",Arguments:[var arg]} copy &&
            Same(copy.TargetMethod.ContainingType,compilation.GetTypeByMetadataName("System.Linq.Enumerable")) &&
            Param(arg,i);
    }

    private static IOperation Unwrap(IOperation o) =>
        o is IConversionOperation { IsImplicit:true, OperatorMethod:null } c ? c.Operand : o;
    private static bool Same(ISymbol? a,ISymbol? b) => SymbolEqualityComparer.Default.Equals(a,b);
}
