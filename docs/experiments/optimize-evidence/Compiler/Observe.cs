using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using System.Security.Cryptography;
using System.Text;

[Generator]
public sealed class Observe : IIncrementalGenerator
{
    // Pin the parts relying on the reviewed editor's call order, session
    // ownership, validation coverage and closed formula grammar.
    private static readonly Dictionary<string,string> Reviewed = new()
    {
        ["Model.cs"]="ca7050fa600dfced6203354614ba129c2741707c4385cd1b705fae49cceb2cf6",
        ["Calculation.cs"]="05d5c4b29a57d7d530dcd154e51658dfdf08d3204ae011a4db63c25ddfbd85e7",
        ["Editor.cs"]="0f3951e8bd19f8079cea69b1bd222ca9db98f03325f2b52de67fee5938f646c4"
    };

    public void Initialize(IncrementalGeneratorInitializationContext context) =>
        context.RegisterSourceOutput(context.CompilationProvider.Combine(context.AdditionalTextsProvider.Collect()),
            (outp, input) => {
                foreach (var (file,hash) in Reviewed)
                {
                    var tree = input.Left.SyntaxTrees.SingleOrDefault(t=>Path.GetFileName(t.FilePath)==file);
                    if (tree is null || !input.Right.Any(a=>a.Path==tree.FilePath) ||
                        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(
                            tree.GetText().ToString().Replace("\r\n","\n")))) != hash) return;
                }
                outp.AddSource("Observe.g.cs", Read(input.Left));
            });

    static IEnumerable<T> All<T>(SyntaxNode node) where T:SyntaxNode => node.DescendantNodes().OfType<T>();
    static string Read(Compilation app)
    {
        SyntaxTree FileOf(string name) => app.SyntaxTrees.Single(t=>Path.GetFileName(t.FilePath)==name);
        var model = FileOf("Model.cs");
        var editor = FileOf("Editor.cs");
        var calc = FileOf("Calculation.cs");
        var rules = All<MethodDeclarationSyntax>(model.GetRoot()).Where(m=>
            m.AttributeLists.Any(a=>a.Attributes.Any(v=>v.Name.ToString()=="Invariant"))).ToArray();
        var root = calc.GetRoot();
        var shift = All<SimpleLambdaExpressionSyntax>(root).First(x=>x.Parameter.Identifier.Text=="shift");
        var minutes = shift.Body.ToString().Replace("shift.Window.", "");
        var cost = All<ImplicitObjectCreationExpressionSyntax>(root).Single(x=>x.ArgumentList.Arguments.Count==5)
            .ArgumentList.Arguments[3].ToString().Replace("factory.Price","price");
        var check = Inspect.Check(app, model, rules, minutes, cost);
        ITypeSymbol Type(string name) => app.GetTypeByMetadataName("FactorySimulator."+name)!;
        bool Attr(string name,string attr) => Type(name).GetAttributes().Any(a=>a.AttributeClass?.ToDisplayString()==attr);
        bool Collection(string owner, string field, string type) =>
            Type(owner).GetMembers(field).OfType<IPropertySymbol>().Single().Type is INamedTypeSymbol t &&
            SymbolEqualityComparer.Default.Equals(t.OriginalDefinition,app.GetTypeByMetadataName("Immutive.ValueCollections."+type));
        bool immutableGraph = new[]{"Factory","FactoryLine","FactoryStep","FactoryMachine","FactoryShift","OperatingWindow"}
            .All(t=>Attr(t,"Immutive.Immutability.ImmutableAttribute"));
        bool indexed = Collection("Factory","Lines","ValueArray`1") && Collection("Factory","Shifts","ValueArray`1")
            && Collection("FactoryMachine","Rates","ValueDictionary`2") &&
            Collection("FactoryLine","Steps","ValueArray`1") && Collection("FactoryStep","Machines","ValueArray`1");
        var selected = All<ElementAccessExpressionSyntax>(root).Single(e=>e.Expression.ToString()=="machine.Rates");
        bool invariant = Attr("OperatingWindow","Immutive.Invariants.GenerateInvariantFactoryAttribute") &&
            rules.Length==2 && rules.All(m=>app.GetSemanticModel(model).GetDeclaredSymbol(m)!.GetAttributes()
                .Any(a=>a.AttributeClass?.ToDisplayString()=="Immutive.Invariants.InvariantAttribute")) &&
            All<InvocationExpressionSyntax>(model.GetRoot()).Count(i=>i.Expression.ToString()=="OperatingWindow.TryCreate")==2;
        bool edits = Attr("Draft","Immutive.StructuralView.GenerateStructureEditsAttribute") &&
            Attr("Draft","Immutive.StructuralView.GenerateStructureSchemaAttribute") &&
            Type("RateRow").GetMembers("Id").Single().GetAttributes().Any(a=>
                a.AttributeClass?.ToDisplayString()=="Immutive.StructuralView.StructureSchemaKeyAttribute");
        string mask = "Facts.None" + (check.Frozen && immutableGraph?" | Facts.Frozen":"") +
            (indexed?" | Facts.Index":"") + (invariant?" | Facts.Window":"") +
            (check.Pure?" | Facts.Pure":"") + (edits?" | Facts.Edits":"");
        var report = SymbolDisplay.FormatLiteral(check.Report,true);
        var number = All<InvocationExpressionSyntax>(model.GetRoot()).Where(i=>i.Expression.ToString()=="Number")
            .ToDictionary(i=>i.ArgumentList.Arguments[0].ToString());
        string Guard(string name)
        {
            var args=number[name].ArgumentList.Arguments;
            var digits=All<InvocationExpressionSyntax>(model.GetRoot()).Single(i=>i.Expression.ToString()=="decimal.Round")
                .ArgumentList.Arguments[1];
            return $"v {(args[2].ToString()=="true"?">":">=")} 0m && v <= {args[1]} && decimal.Round(v,{digits}) == v";
        }
        string Locations(SyntaxTree tree, string from, string call)
        {
            var sem=app.GetSemanticModel(tree);
            var sites=All<InvocationExpressionSyntax>(tree.GetRoot()).Where(i=>i.Expression.ToString()==call &&
                (from=="*" || i.Ancestors().OfType<MethodDeclarationSyntax>().FirstOrDefault()?.Identifier.Text==from));
            return string.Join("\n",sites.Select(i=>sem.GetInterceptableLocation(i)!.GetInterceptsLocationAttributeSyntax()));
        }
        // Bind once to the fields returned by Editor.Field. RuntimeId measures
        // the alternative of asking EditField.Id after every successful write.
        var binding = All<MethodDeclarationSyntax>(editor.GetRoot()).Single(m=>m.Identifier.Text=="Field");
        var tokens = All<SwitchExpressionArmSyntax>(binding).Where(a=>a.Expression is MemberAccessExpressionSyntax)
            .Select(a=>{
                string name=a.Expression.ToString()[2..].Replace(".ByKey(id).","/e/m:");
                return a.Pattern+" => "+SymbolDisplay.FormatLiteral("auto:m:"+name,true)+",";
            });
        var setters = All<InvocationExpressionSyntax>(editor.GetRoot()).Where(i=>i.Expression.ToString()=="value.Set")
            .Select(i=>{
                var sem=app.GetSemanticModel(editor);
                var method=(IMethodSymbol)sem.GetSymbolInfo(i).Symbol!;
                var t=method.Parameters.Single().Type.ToDisplayString();
                return $$"""
                    {{sem.GetInterceptableLocation(i)!.GetInterceptsLocationAttributeSyntax()}}
                    internal static void Apply(this EditField<{{t}}> field, {{t}} value)
                    {
                        field.Set(value);
                        if (Trial.Listening) Trial.Note(field{{(t=="decimal"?",field.Value":"")}});
                    }
                    """;
            });
        return $$"""
            // <auto-generated/>
            #nullable enable
            using Immutive.StructuralView.Editing;
            namespace System.Runtime.CompilerServices
            {
                [System.AttributeUsage(System.AttributeTargets.Method, AllowMultiple=true)]
                file sealed class InterceptsLocationAttribute(int version, string data) : System.Attribute
                {
                    public int Version => version;
                    public string Data => data;
                }
            }
            namespace FactorySimulator
            {
                internal static partial class Plan
                {
                    static partial void Collect(ref Facts facts, ref string report)
                    {
                        facts={{mask}};
                        Path=c=>(c.Table,c.Field) switch
                        {
                            {{string.Join("\n",tokens)}}
                            _=>null
                        };
                        report={{report}};
                        Price=v=>{{Guard("draft.Price")}};
                        Speed=v=>{{Guard("row.Speed")}};
                        Minutes=(Start,End,BreakMinutes)=>{{minutes}};
                        Cost=(energy,price,output)=>{{cost}};
                        Selected=(machine,line)=>{{selected}}.Id;
                    }
                    {{string.Join("\n",setters)}}
                    {{Locations(editor,"*","Factory.Calculate")}}
                    internal static Result Calculate(Draft input) => Trial.Calculate(input);
                    {{Locations(editor,"Restore","Factory.Validate")}}
                    internal static IReadOnlyList<Problem> Validate(Draft input) => Trial.Validate(input);
                    {{Locations(calc,"Calculate","Build")}}
                    internal static Factory Build(Draft input) => Trial.Built(input,Factory.Build(input));
                }
                internal sealed partial class Editor
                {
                    {{Locations(editor,"Set","Write")}}
                    private static bool ObservedWrite(DraftEditSession edit, Cell cell, string text)
                    {
                        Trial.Open(edit,cell);
                        return Write(edit,cell,text);
                    }
                    {{Locations(editor,"Set","Snapshot")}}
                    private static Draft ObservedSnapshot(DraftEditSession edit)
                    {
                        var next = Trial.Share(edit) ?? Snapshot(edit);
                        Trial.Close(edit,next);
                        return next;
                    }
                }
            }
            """;
    }
}
