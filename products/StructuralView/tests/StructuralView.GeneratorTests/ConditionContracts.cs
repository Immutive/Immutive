using System.Runtime.Loader;
using Immutive.StructuralView.Generator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

internal static class ConditionContracts
{
    private const string Model = """
        using Immutive.StructuralView;
        namespace Ordering;
        [GenerateStructureSchema("order")]
        public sealed record Order(Line[] Lines, Line[] Previous, Batch Stock, Batch Reserved);
        public sealed record Batch(Line[] Items, Line[][]? Shelves = null);
        public sealed record Line(int Price, Product Product, Line[]? Children = null);
        public sealed record Product([property: StructureSchemaMemberId("sku")] string Code, Product? Next = null);
        [GenerateStructureSchema("part")]
        public sealed record Part(int Id, Part[] Children);
        """;
    private const string Valid = """
        using System;
        using System.Linq;
        using Immutive.StructuralView;
        using Ordering;
        public static class Check
        {
            public static void Run()
            {
                var f = Order.StructureFields;
                var lines = f.Lines;
                var schema = Order.StructureSchema;
                var order = new Order([new(5, new("A", new("Y")), [new(4, new("Z"))]), new(8, new("B", new("X")))],
                    [new(50, new("Z"))], new([new(20, new("Q"))], [[new(30, new("R"))]]), new([]));
                if (!ReferenceEquals(lines.Price, f.Lines.Price)) throw new Exception("same condition allocated twice");
                var a = lines.Where(lines.Product.Code, code => code == "A").Price;
                var b = lines.WhereDisplayValue(lines.Product.Next.Code, new(), text => text == "X").Price;
                var c = f.Stock.Items.Where(f.Stock.Items.Price, value => value > 10).Price;
                var children = lines.ByIndex(0).Children;
                var d = children.Where(children.Product.Code, code => code == "Z").Price;
                var chosen = schema.Select(a, b, c, d);
                if (chosen.Read(order).Values.Select(v => v.Value).ToArray() is not [5, 8, 20, 4])
                    throw new Exception("group or recursive predicate");
                var shelf = f.Stock.Shelves.ByIndex(0);
                var priceOnShelf = shelf.Where(shelf.Product.Code, code => code == "R").Price;
                if (schema.Select(priceOnShelf).Read(order).Values.Single().Value is not 30)
                    throw new Exception("nested sequence predicate");
                try { chosen.SaveSelection(); throw new Exception("predicate was saved"); }
                catch (NotSupportedException) { }
                var saved = schema.Select(lines.ByIndex(1).Product.Code).SaveSelection();
                if (schema.RestoreSelection(saved).Read(order).Values.Single().Value is not "B")
                    throw new Exception("saved item");
                StructureField<Line,int> price = lines.Price;
                var explicitShared = f.Previous.Source.Where(price, x => x > 10).Get(price);
                if (schema.Select(explicitShared).Read(order).Values.Single().Value is not 50)
                    throw new Exception("explicitly shared predicate");
                var parts = Part.StructureFields.Children;
                var part = Part.StructureSchema.Select(parts.Where(parts.Id, x => x > 1).Id);
                if (part.Read(new(3, [new(1, []), new(2, [])])).Values.Single().Value is not 2)
                    throw new Exception("recursive root predicate");
            }
        }
        """;
    private const string Invalid = """
        using Immutive.StructuralView;
        using Ordering;
        public static class Invalid
        {
            public static void Run()
            {
                var f = Order.StructureFields;
                var lines = f.Lines;
                _ = lines.Where(f.Previous.Price, value => value < 6);
                _ = lines.WhereDisplayValue(f.Previous.Product.Code, new(), text => true);
                _ = lines.Where(lines.All().Children.Price, value => true);
                _ = f.Stock.Items.Where(f.Reserved.Items.Price, value => true);
                _ = f.Stock.Shelves.All().Where(f.Reserved.Shelves.All().Price, value => true);
                _ = lines.Where(lines.Product.Code, (int value) => true);
                _ = Part.StructureSchema.Select(Part.StructureFields.Children.Id);
            }
        }
        """;

    internal static void Verify(MetadataReference[] references, CSharpParseOptions options)
    {
        var settings = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,
            nullableContextOptions: NullableContextOptions.Enable);
        CSharpCompilation Compile(string name, string source) => CSharpCompilation.Create(name,
            [CSharpSyntaxTree.ParseText(source, options)], references, settings);
        var input = Compile("Ordering", Model);
        var driver = CSharpGeneratorDriver.Create([new StructureSchemaGenerator().AsSourceGenerator()], parseOptions: options);
        driver.RunGeneratorsAndUpdateCompilation(input, out var model, out var diagnostics);
        if (!diagnostics.IsEmpty) throw new Exception(string.Join("\n", diagnostics));
        byte[] Emit(Compilation compilation)
        {
            using var image = new MemoryStream();
            var result = compilation.Emit(image);
            var problems = result.Diagnostics.Where(d => d.Severity is DiagnosticSeverity.Error or DiagnosticSeverity.Warning).ToArray();
            if (problems.Length != 0) throw new Exception(string.Join("\n", problems.Select(p => p.ToString())));
            return image.ToArray();
        }
        var assembly = Emit(model);
        var reference = MetadataReference.CreateFromImage(assembly);
        var valid = Emit(Compile("Check", Valid).AddReferences(reference));
        var context = new AssemblyLoadContext("condition", true);
        try
        {
            context.LoadFromStream(new MemoryStream(assembly));
            var client = context.LoadFromStream(new MemoryStream(valid));
            client.GetType("Check")!.GetMethod("Run")!.Invoke(null, null);
        }
        finally { context.Unload(); }
        var errors = Compile("Invalid", Invalid).AddReferences(reference).GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
        var invalidLines = Invalid.Split('\n')
            .Select((text, index) => (text, index))
            .Where(line => line.text.TrimStart().StartsWith("_ =", StringComparison.Ordinal))
            .Select(line => line.index);
        if (!errors.Select(e => e.Location.GetLineSpan().StartLinePosition.Line).Distinct().Order().SequenceEqual(invalidLines)
            || errors.Any(e => e.Id is not ("CS1503" or "CS0411" or "CS1661" or "CS1678")))
            throw new Exception(string.Join("\n", errors.Select(d => d.ToString())));
    }
}
