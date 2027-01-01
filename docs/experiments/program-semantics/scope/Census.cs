using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Microsoft.CodeAnalysis.SpecialType;

internal static class Census
{
    private const string Globals = """
        global using System;
        global using System.IO;
        global using System.Linq;
        global using System.Collections.Generic;
        global using System.Threading;
        global using System.Threading.Tasks;
        """;

    internal static void Run(string root, string[] paths)
    {
        var runtime = Path.GetDirectoryName(typeof(object).Assembly.Location);
        var refs = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Where(p => Path.GetDirectoryName(p) == runtime)
            .Append(typeof(Compilation).Assembly.Location).Append(typeof(CSharpCompilation).Assembly.Location)
            .Distinct().Select(p => MetadataReference.CreateFromFile(p)).ToArray();
        var options = new CSharpParseOptions(LanguageVersion.CSharp14)
            .WithFeatures([new KeyValuePair<string, string>("FileBasedProgram", "true")]);
        var seen = new HashSet<(string Category, string Path, int Offset)>();
        int Count(string category) => seen.Count(x => x.Category == category);

        Survey("control", new() { ["control.cs"] = """
            using I = global::System.Int32;
            static class Check {
            #if CUSTOM
                public static I ByAlias(ref I x) => x;
            #else
                public static System.Int32 ByName(global::System.Int32 x) => x;
            #endif
            }
            """ });
        if (Count("candidate") != 2 || Count("intAlias") != 1 || Count("otherSpelling") != 2)
            throw new InvalidOperationException("Missed alias, qualified name or conditional branch");
        Console.WriteLine("PASS controls ByName(int) and ByAlias(ref int)");
        seen.Clear();
        foreach (var product in paths.GroupBy(p => p.Split('/')[1]))
            Survey(product.Key, product.ToDictionary(p => p, p => File.ReadAllText(Path.Combine(root, p))));

        Console.WriteLine($"files={paths.Length} bodies={Count("body")} static={Count("static")} " +
            $"plain={Count("plain")} nonExtension={Count("nonExtension")} intInputs={Count("intInputs")}");
        Console.WriteLine($"aliases={Count("alias")} intAliases={Count("intAlias")} " +
            $"intReturns={Count("int")} otherSpelling={Count("otherSpelling")} staticInt={Count("staticInt")} " +
            $"plainInt={Count("plainInt")} tools={Count("tools")} staticIntShape={Count("staticIntShape")}");
        Console.WriteLine($"candidates={Count("candidate")} unresolved={Count("unresolved")} scalar={Count("scalar")}");

        void Survey(string name, Dictionary<string, string> files)
        {
            var symbols = files.Values.SelectMany(text => CSharpSyntaxTree.ParseText(text, options).GetRoot()
                    .DescendantTrivia(descendIntoTrivia: true).Where(t => t.IsDirective)
                    .Select(t => t.GetStructure()).OfType<ConditionalDirectiveTriviaSyntax>())
                .SelectMany(d => d.Condition.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>())
                .Select(i => i.Identifier.ValueText).Distinct().Order(StringComparer.Ordinal).ToArray();
            if (symbols.Length >= 31) throw new InvalidOperationException("Too many conditional symbols");
            Console.WriteLine($"{name} files={files.Count} combinations={1 << symbols.Length} symbols={string.Join(',', symbols)}");
            for (int mask = 0; mask < 1 << symbols.Length; mask++)
            {
                var parse = options.WithPreprocessorSymbols(symbols.Where((_, i) => (mask & (1 << i)) != 0));
                var trees = files.Select(f => CSharpSyntaxTree.ParseText(f.Value, parse, f.Key)).ToArray();
                var compilation = CSharpCompilation.Create("Survey", trees.Append(CSharpSyntaxTree.ParseText(Globals, parse)),
                    refs, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true));
                foreach (var tree in trees) Inspect(compilation.GetSemanticModel(tree));
            }
        }

        void Inspect(SemanticModel model)
        {
            var tree = model.SyntaxTree;
            if (tree.GetDiagnostics().FirstOrDefault(d => d.Severity == DiagnosticSeverity.Error) is { } error)
                throw new InvalidOperationException(error.ToString());
            var syntax = tree.GetRoot();
            foreach (var u in syntax.DescendantNodes().OfType<UsingDirectiveSyntax>().Where(u => u.Alias != null))
            {
                seen.Add(("alias", tree.FilePath, u.SpanStart));
                if (model.GetDeclaredSymbol(u)?.Target is ITypeSymbol { SpecialType: System_Int32 })
                    seen.Add(("intAlias", tree.FilePath, u.SpanStart));
            }
            foreach (var d in syntax.DescendantNodes().OfType<MethodDeclarationSyntax>())
            {
                if (d.Body == null && d.ExpressionBody == null) continue;
                var m = model.GetDeclaredSymbol(d) ?? throw new InvalidOperationException($"Unbound method in {tree.FilePath}");
                void Add(string category, bool list = false)
                {
                    // Union each predicate separately across configurations at the identifier's source position.
                    if (seen.Add((category, tree.FilePath, d.Identifier.SpanStart)) && list && tree.FilePath != "control.cs")
                        Console.WriteLine($"{category} {tree.FilePath}:{d.GetLocation().GetLineSpan().StartLinePosition.Line + 1} {m.ReturnType} {m}");
                }
                Add("body");
                bool integer = m.ReturnType.SpecialType == System_Int32;
                if (integer) Add("int");
                if (integer && d.ReturnType.ToString() != "int") Add("otherSpelling");
                if (!m.IsStatic) continue;
                Add("static");
                bool modes = m.RefKind == RefKind.None && m.Parameters.All(p => p.RefKind is RefKind.None or RefKind.Ref);
                bool inputs = modes && m.Parameters.All(p => p.Type.SpecialType == System_Int32);
                if (integer) Add("staticInt");
                if (integer && inputs) Add("staticIntShape");
                if (m.MethodKind != MethodKind.Ordinary || m.IsGenericMethod ||
                    m.ContainingType.IsGenericType || m.ContainingType.ContainingType != null) continue;
                Add("plain");
                if (!m.IsExtensionMethod) Add("nonExtension");
                if (integer) Add("plainInt", true);
                if (integer && tree.FilePath.Contains("/tools/", StringComparison.Ordinal)) Add("tools");
                if (inputs) Add("intInputs");
                if (integer && inputs) Add("candidate", true);
                else if (modes && MaybeInt(m.ReturnType) && m.Parameters.All(p => MaybeInt(p.Type))) Add("unresolved", true);
                if (modes && Scalar(m.ReturnType) && m.Parameters.All(p => Scalar(p.Type))) Add("scalar", true);
            }
        }
    }

    private static bool MaybeInt(ITypeSymbol t) => t.TypeKind == TypeKind.Error || t.SpecialType == System_Int32;
    private static bool Scalar(ITypeSymbol t) => t.SpecialType is System_Boolean or System_Char or
        System_SByte or System_Byte or System_Int16 or System_UInt16 or System_Int32 or System_UInt32 or
        System_Int64 or System_UInt64;
}
