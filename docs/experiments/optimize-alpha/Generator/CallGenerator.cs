using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Microsoft.CodeAnalysis.SpecialType;

namespace Immutive.Optimize.Generation;

[Generator(LanguageNames.CSharp)]
public sealed class CallGenerator : IIncrementalGenerator
{
    private static readonly DiagnosticDescriptor NoSite = new(
        "IMOPT001","No eligible call site",
        "No direct call eligible for '{0}'. Check the fully qualified method name, signature and expression-tree context",
        "Immutive.Optimize",DiagnosticSeverity.Warning,true);

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var names = context.AnalyzerConfigOptionsProvider.Select(static (provider,_) =>
            provider.GlobalOptions.TryGetValue("build_property._ImmutiveOptimizeTargets",out var list) ? list : "");
        context.RegisterSourceOutput(context.CompilationProvider.Combine(names),
            static (output,input) => Generate(output,input.Left,input.Right));
    }

    private enum Plan { None, Text, Number, Date, Power }
    private static Plan Identify(IMethodSymbol m,Compilation source,bool auto)
    {
        if (m is not {MethodKind:MethodKind.Ordinary, IsStatic:true, IsGenericMethod:false, IsAbstract:false,
            IsVirtual:false, IsVararg:false, RefKind:RefKind.None,
            ContainingType:{ IsGenericType:false, IsFileLocal:false, IsExtension:false, ContainingType:null }} ||
            m.DeclaredAccessibility is not (Accessibility.Public or Accessibility.Internal) ||
            m.ContainingType.DeclaredAccessibility is not (Accessibility.Public or Accessibility.Internal) ||
            !source.IsSymbolAccessibleWithin(m,source.Assembly) ||
            m.GetAttributes().Any(a=>a.AttributeClass?.Name is "ObsoleteAttribute" or "UnmanagedCallersOnlyAttribute" or "ConditionalAttribute"))
            return Plan.None;
        var type=m.ContainingType;
        bool Same(ITypeSymbol actual,string metadataName) =>
            SymbolEqualityComparer.Default.Equals(actual,source.GetTypeByMetadataName(metadataName));
        bool big=type.Name=="BigInteger" && type.ContainingAssembly.Name=="System.Runtime.Numerics" &&
            Same(type,"System.Numerics.BigInteger");
        if (auto && m.Name=="Pow" && big && m.Parameters is [var number,{ Type.SpecialType:System_Int32 }] &&
            SymbolEqualityComparer.Default.Equals(number.Type,type)) return Plan.Power;
        if (auto && m.Name=="TryParseExact" && type.SpecialType==System_DateTime &&
            m.Parameters is [{Type.SpecialType:System_String},{Type.SpecialType:System_String},var provider,var style,
                {Type.SpecialType:System_DateTime,RefKind:RefKind.Out}] &&
            Same(provider.Type,"System.IFormatProvider") && Same(style.Type,"System.Globalization.DateTimeStyles"))
            return Plan.Date;
        if (auto && m.Name=="Parse" && (big || type.SpecialType is System_Decimal or System_Double or System_Single
                or System_Int32 or System_Int64 or System_UInt32 or System_UInt64) &&
            m.Parameters is [{Type.SpecialType:System_String},var format] && Same(format.Type,"System.IFormatProvider"))
            return Plan.Number;
        if (m.Parameters is not [{Type.SpecialType:System_String,RefKind:RefKind.None,IsOptional:false,IsParams:false}] ||
            m.ReturnType.SpecialType is not (System_String or System_Int32 or System_Int64 or System_Double or System_Decimal) ||
            !Same(type,type.ToDisplayString())) return Plan.None;
        if (!auto) return Plan.Text;
        if (type.SpecialType!=SpecialType.None || type.ContainingAssembly.Name is "System" or "netstandard" ||
            type.ContainingAssembly.Name.StartsWith("System.",StringComparison.Ordinal)) return Plan.None;
        // Exclude obviously dissimilar source bodies. For opaque metadata the
        // signature is only a hint. A loaded-body check still gates every adapter.
        if (m.DeclaringSyntaxReferences is [var site] && site.GetSyntax() is MethodDeclarationSyntax code)
        {
            string required = m.ReturnType.SpecialType==System_String ? "Split" : "Parse";
            if (!code.DescendantNodes().OfType<IdentifierNameSyntax>().Any(n=>n.Identifier.ValueText==required))
                return Plan.None;
        }
        return Plan.Text;
    }

    private static void Generate(SourceProductionContext output,Compilation source,string configuration)
    {
        if (string.IsNullOrWhiteSpace(configuration) || configuration=="off") return;
        bool auto=configuration=="auto";
        var requested=configuration.Split(',',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries)
            .ToHashSet(StringComparer.Ordinal);
        var names=requested.Select(n=>n[(n.LastIndexOf('.')+1)..]).ToHashSet(StringComparer.Ordinal);
        var token=output.CancellationToken;
        var missed=new SortedSet<string>(requested,StringComparer.Ordinal);
        var known=new Dictionary<IMethodSymbol,Plan>(SymbolEqualityComparer.Default);
        var expression=source.GetTypeByMetadataName("System.Linq.Expressions.Expression`1");
        var text=new StringBuilder("""
            // <auto-generated/>
            #nullable disable
            #pragma warning disable CS0436
            namespace System.Runtime.CompilerServices
            {
                [global::System.AttributeUsage(global::System.AttributeTargets.Method, AllowMultiple=true)]
                file sealed class InterceptsLocationAttribute(int version, string data) : global::System.Attribute
                {
                    public int Version => version;
                    public string Data => data;
                }
            }
            namespace Immutive.Optimize.Generated
            {

            """);
        int index=0;
        foreach (var tree in source.SyntaxTrees)
        {
            token.ThrowIfCancellationRequested();
            SemanticModel? model=null;
            foreach (var call in tree.GetRoot(token).DescendantNodes().OfType<InvocationExpressionSyntax>())
            {
                var name=call.Expression switch
                {
                    IdentifierNameSyntax id=>id.Identifier.ValueText,
                    MemberAccessExpressionSyntax { Name:IdentifierNameSyntax id }=>id.Identifier.ValueText,
                    _=>null
                };
                if (name==null || (!auto && !names.Contains(name))) continue;
                if (auto && call.ArgumentList.Arguments.Count>1 && name is not ("Parse" or "Pow" or "TryParseExact")) continue;
                model??=source.GetSemanticModel(tree);
                if (model.GetSymbolInfo(call,token).Symbol is not IMethodSymbol symbol) continue;
                var target=symbol.ReducedFrom ?? symbol;
                if (!known.TryGetValue(target,out var plan)) known[target]=plan=Identify(target,source,auto);
                if (plan==Plan.None) continue;
                // Leave the framework call in a thin wrapper untouched. Otherwise
                // we invalidate the very IL being verified at the outer call site
                // and change what a method-group control measures.
                if (plan==Plan.Number && model.GetEnclosingSymbol(call.SpanStart,token) is IMethodSymbol owner &&
                    Identify(owner,source,true)==Plan.Text &&
                    (call.Parent is ArrowExpressionClauseSyntax ||
                     call.Parent is ReturnStatementSyntax { Parent: BlockSyntax { Statements.Count:1 } }))
                    continue;
                string key=target.ContainingType.ToDisplayString()+"."+target.Name;
                if (!auto && !requested.Contains(key) ||
                    model.GetInterceptableLocation(call,token) is not { } location ||
                    model.GetInterceptorMethod(call,token)!=null) continue;
                if (call.Ancestors().Any(a=>a is QueryExpressionSyntax ||
                    a is AnonymousFunctionExpressionSyntax lambda &&
                    model.GetTypeInfo(lambda,token).ConvertedType is INamedTypeSymbol type &&
                    SymbolEqualityComparer.Default.Equals(type.OriginalDefinition,expression))) continue;
                missed.Remove(key);
                var origin=target.Locations.Any(l=>l.IsInSource)?"source":plan==Plan.Text?"reference":"framework";
                var label=SymbolDisplay.FormatLiteral($"{origin}:{key}#{index+1}",true);
                var file=SymbolDisplay.FormatLiteral(Path.GetFileName(tree.FilePath),true);
                text.AppendLine($"    // {label} in {file}, line {call.GetLocation().GetLineSpan().StartLinePosition.Line+1}");
                Emit(text,++index,target,plan,location.GetInterceptsLocationAttributeSyntax(),label,auto);
            }
        }
        if (!auto) foreach (var name in missed) output.ReportDiagnostic(Diagnostic.Create(NoSite,Location.None,name));
        if (index!=0) output.AddSource("OptimizedCalls.g.cs",text.AppendLine("}").ToString());
    }

    private static void Emit(StringBuilder text,int id,IMethodSymbol m,Plan plan,string attribute,string label,bool auto)
    {
        string Type(ITypeSymbol t)=>t.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
        var original=Type(m.ContainingType)+".@"+m.Name;
        var result=Type(m.ReturnType);
        string args=string.Join(", ",m.Parameters.Select((p,i)=>
            (p.RefKind==RefKind.Out?"out ":m.IsExtensionMethod && i==0?"this ":"")+Type(p.Type)+" p"+i));
        string values=string.Join(", ",m.Parameters.Select((p,i)=>(p.RefKind==RefKind.Out?"out ":"")+"p"+i));
        text.AppendLine($"    file static class Call{id} {{");
        if (!auto)
        {
            text.AppendLine($"        private static readonly global::System.Func<string,{result}> Invoke =");
            text.AppendLine($"            global::Immutive.Optimize.Optimizer.Bind<{result}>({original});");
            text.AppendLine("        "+attribute);
            text.AppendLine($"        internal static {result} Run({args}) => Invoke(p0);");
        }
        else
        {
            var (adapter,extra,call)=plan switch {
                Plan.Text=>($"TextSite<{result}>",", "+original,"Invoke"),
                Plan.Number=>($"NumberSite<{result}>","","Parse"),
                Plan.Date=>("FrameworkSite","","Date"),
                _=>("FrameworkSite","","Pow")
            };
            text.AppendLine($"        [global::System.ThreadStatic] private static global::Immutive.Optimize.{adapter} Site;");
            text.AppendLine("        [global::System.ThreadStatic] private static int Seen;");
            text.AppendLine("        "+attribute);
            text.AppendLine($"        internal static {result} Run({args}) {{");
            text.AppendLine($"            if (Seen != 64) {{ if (Seen < 64) ++Seen; return {original}({values}); }}");
            text.AppendLine($"            return (Site ??= new({label}{extra})).{call}({values}, ref Seen);");
            text.AppendLine("        }");
        }
        text.AppendLine("    }");
    }
}
