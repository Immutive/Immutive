using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

// Closed trusted source family, not a recognizer for arbitrary C#.
// Diagnose against the same generator output that we subsequently execute.
record Decision(string Name, string Field, bool Editor, string Reason)
{
    public static Decision Discover(Compilation code, SyntaxTree tree, IEnumerable<Diagnostic> findings)
    {
        var model = code.GetSemanticModel(tree);
        var methods = tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>()
            .ToDictionary(m => m.Identifier.ValueText);
        var batch = code.GetTypeByMetadataName("Batch")!;
        bool Same(ISymbol? a, ISymbol? b) => SymbolEqualityComparer.Default.Equals(a,b);
        bool Marked(ISymbol s,string name) => s.GetAttributes()
            .Any(a => Same(a.AttributeClass,code.GetTypeByMetadataName(name)));
        bool Is(MethodDeclarationSyntax method,string expr) =>
            SyntaxFactory.AreEquivalent(method.ExpressionBody?.Expression,SyntaxFactory.ParseExpression(expr));

        var total = methods["Total"];
        var projection = total.DescendantNodes().OfType<SimpleLambdaExpressionSyntax>().Single();
        var read = projection.DescendantNodes().OfType<MemberAccessExpressionSyntax>().Single();
        if (model.GetSymbolInfo(read).Symbol is not IPropertySymbol prop ||
            !Same(prop.ContainingType,batch) || prop.Type.SpecialType != SpecialType.System_Int32)
            throw new Exception("Selector shape outside the fixture");
        var field = prop.Name;
        var editor = code.GetTypeByMetadataName("BatchEditSession") != null &&
            code.GetTypeByMetadataName("BatchStructureEditing+Fields0")?.GetMembers(field).SingleOrDefault()
                is IPropertySymbol { Type: INamedTypeSymbol edit } &&
            Same(edit,code.GetTypeByMetadataName("Immutive.StructuralView.Editing.EditField`1")!
                .Construct(prop.Type));
        Decision Full(string reason) => new("full",field,editor,reason);

        if (findings.Any()) return Full(string.Join("+",findings.Select(d=>d.Id).Distinct()));
        if (!batch.IsSealed || !Marked(batch,"Immutive.Immutability.ImmutableAttribute"))
            return Full("unchecked-row");
        var score = methods["Penalty"];
        var symbol = model.GetDeclaredSymbol(score)!;
        if (!Marked(symbol,"Immutive.Purity.PureAttribute")) return Full("unchecked-selector");
        if (!Is(total,$"rows.Sum(row => Penalty(row.{field}))") || !Is(score,"(long)count * count") ||
            model.GetOperation(total.ExpressionBody!.Expression) is not IInvocationOperation sum ||
            !Same(sum.TargetMethod.ContainingType,code.GetTypeByMetadataName("System.Linq.Enumerable")) ||
            sum.Type?.SpecialType != SpecialType.System_Int64 ||
            !Same(model.GetSymbolInfo(projection.Body).Symbol,symbol))
            return Full("unknown-sum");
        var replace = methods["Replace"];
        var list = code.GetTypeByMetadataName("Immutive.ValueCollections.ValueList`1")!.Construct(batch);
        if (!Same(model.GetDeclaredSymbol(total)!.Parameters[0].Type,list) ||
            !Is(replace,"rows.SetItem(index, next)") ||
            model.GetOperation(replace.ExpressionBody!.Expression) is not IInvocationOperation change ||
            !Same(change.TargetMethod.ContainingType,list))
            return Full("unknown-update");

        var range = prop.GetAttributes().SingleOrDefault(a => Same(a.AttributeClass,
            code.GetTypeByMetadataName("System.ComponentModel.DataAnnotations.RangeAttribute")));
        if (Marked(batch,"Immutive.Invariants.GenerateInvariantFactoryAttribute") &&
            batch.GetMembers("TryCreate").Any(m=>m.DeclaringSyntaxReferences.Any(r=>r.SyntaxTree!=tree)) &&
            range?.ConstructorArguments is [{Value:int low},{Value:int high}])
        {
            var worst = Math.Max((long)low*low,(long)high*high);
            // No prefix or sum excluding one row can exceed Count * max squared score.
            if (worst <= long.MaxValue / int.MaxValue)
                return new("delta",field,editor,$"max={worst}");
        }
        // A useful counterexample: lack of Range does not force a rescan for a
        // nonnegative sum. A checked final addition detects every possible overflow.
        return new("checked",field,editor,"unbounded");
    }

    public string Emit()
    {
        string install = Editor ? $$"""
            var edit = Batch.StructureSchema.BeginEdit(rows[index]);
            if (units) edit.Fields.Units.Set(value); else edit.Fields.Station.Set(value);
            if (!edit.TryBuild(out var next,out _)) return false;
            """ : """
            var item = rows[index];
            if (!Batch.TryCreate(units ? value : item.Units, units ? item.Station : value,
                out var next,out _)) return false;
            """;
        string expression = $"Last - Schedule.Penalty(before[index].{Field}) + Schedule.Penalty(next.{Field})";
        if (Name=="checked") expression = $"checked({expression})";
        string keep = Editor ? $"if (!edit.Fields.{Field}.IsChanged) {{ Skips++; previous=rows; return true; }}" : "";
        string delta = Name=="full" ? "" : $$"""
            if (object.ReferenceEquals(previous,before))
            {
                {{keep}}
                Last = {{expression}};
                previous = rows;
                Patches++;
                return true;
            }
            """;
        return $$"""
            public sealed class Auto
            {
                private Rows previous;
                public long Last;
                public int Scans, Patches, Skips;
                public void Scan(Rows rows)
                {
                    Last = Schedule.Total(rows);
                    previous = rows;
                    Scans++;
                }
                public bool Apply(ref Rows rows,int index,bool units,int value)
                {
                    {{install}}
                    var before = rows;
                    rows = Schedule.Replace(rows,index,next);
                    {{delta}}
                    Scan(rows);
                    return true;
                }
            }
            """;
    }
}
