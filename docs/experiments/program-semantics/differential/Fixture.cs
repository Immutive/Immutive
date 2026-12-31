using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

internal sealed record Observation(string Method, int[] Inputs, int[] Cells, int? Result, int[] After);

internal static class Fixture
{
    internal static (CSharpCompilation Source, byte[] Image, string[] Names) Compile()
    {
        var random = new Random(626);
        string Pick(params string[] choices) => choices[random.Next(choices.Length)];
        string Arg() => Pick("a", "b", "c");
        string Number() => Pick("0", "1", "2", "7", "-2147483648", "2147483647", "-1", "-2");
        string Expr() => $"{Pick("checked", "unchecked")}({Arg()} {Pick("+", "-")} ({Number()}))";
        string Test() => $"{Arg()} {Pick("==", "!=", "<", "<=", ">", ">=")} {Pick(Arg(), Number())}";
        string Call() => $"Apply(ref {Arg()}, ref {Arg()}, ref {Arg()})";

        List<string> bodies =
        [
            "a = checked(a + 1); b = unchecked(b - 1); return c;",
            "int old = c; c = a; a = b; b = old; return c;",
            "int old = a; a = checked(a + 1); return checked(a - old);",
            "int old = b; b = unchecked(b + 1); return checked(b - old);",
            "a = checked(a - (-2147483648)); return b;",
            "a = unchecked(a + (-2147483648)); return a;",
            "int x = a; a = unchecked(x + 2147483647); return checked(x - a);",
            "if (a == 2147483647 || Apply(ref a,ref a,ref a) != a) return 41; return c;",
            "if (a == b && Apply(ref b,ref a,ref c) > a) return 31; return c;",
            "return Pick(Apply(ref a,ref b,ref c), Apply(ref b,ref c,ref a), Apply(ref c,ref a,ref b));",
            "return Pick(a, Apply(ref b,ref c,ref a), a);",
            "return Pick(Apply(ref b,ref c,ref a), a, Apply(ref a,ref b,ref c));",
            "int old = a; return b;",
            "int old = a; return old * 0;",
            "if (a == b) { a = 1; b = 2; } else { b = 2; a = 1; } return c;",
            "if (a > -3 && a < 3) while (a < 3) { a = checked(a + 1); } return a;",
            "if (a == -2147483648) { a = unchecked(a - 1); } return b;",
            "if (a == 2147483647) { a = unchecked(a + 1); } return b;",
            "if (a > 2147483642) while (a < 2147483647) { a = checked(a + 1); } return a;"
        ];
        for (int i = 0; i < 110; i++)
            bodies.Add(random.Next(6) switch
            {
                0 => $"{Arg()}={Expr()}; {Arg()}={Expr()}; return {Arg()};",
                1 => $"int old={Arg()}; {Arg()}={Expr()}; return {Test()} ? old : {Expr()};",
                2 => $"if ({Test()} && {Test()}) {{ {Arg()}={Expr()}; }} else {{ {Arg()}={Expr()}; }} return {Arg()};",
                3 => $"int left={Call()}; return {Test()} ? left : {Call()};",
                4 => $"if ({Test()} || {Test()}) {{ {Arg()}={Expr()}; }} return {Call()};",
                _ => $"return Pick({Expr()}, {Call()}, {Expr()});"
            });

        string[] names = [.. Enumerable.Range(0, bodies.Count).Select(i => $"K{i}")];
        var methods = bodies.Select((body, i) =>
            $"public static int {names[i]}(ref int a, ref int b, ref int c) {{ {body} }}");
        string source = $$"""
            public static class Generated
            {
                static int Apply(ref int a, ref int b, ref int c) { a = checked(a + 1); b = unchecked(b - 1); return c; }
                static int Pick(int a, int b, int c) => b;
                {{string.Join("\n", methods)}}
            }
            """;
        var compilation = CSharpCompilation.Create("Subject", [CSharpSyntaxTree.ParseText(source, path: "Generated.cs")],
            [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,
                optimizationLevel: OptimizationLevel.Release, deterministic: true));
        using var stream = new MemoryStream();
        var result = compilation.Emit(stream);
        if (!result.Success) throw new InvalidOperationException(string.Join("\n", result.Diagnostics));
        return (compilation, stream.ToArray(), names);
    }

    private delegate int ThreeRefs(ref int a, ref int b, ref int c);

    // Only the child process executes code, compiled here from the fixed templates.
    internal static IEnumerable<Observation> Replay()
    {
        var (_, image, names) = Compile();
        var type = Assembly.Load(image).GetType("Generated", throwOnError: true)!;
        int[][] partitions = [[0, 0, 0], [0, 0, 1], [0, 1, 0], [0, 1, 1], [0, 1, 2]];
        int[] edges = [int.MinValue, int.MinValue + 1, -3, -2, -1, 0, 1, 2, 3, 41,
                       int.MaxValue - 2, int.MaxValue - 1, int.MaxValue];
        foreach (var name in names)
        {
            var invoke = type.GetMethod(name)!.CreateDelegate<ThreeRefs>();
            foreach (var p in partitions)
            for (int i = 0; i < edges.Length; i++)
            for (int variant = 0; variant < 3; variant++)
            {
                int[] slots = [edges[i], edges[variant == 0 ? i : (i + 3) % edges.Length],
                               edges[variant switch { 0 => i, 1 => (i + 7) % edges.Length, _ => edges.Length - 1 - i }]];
                int[] Values() => [.. p.Select(j => slots[j])];
                var inputs = Values();
                int? result = null;
                try { result = invoke(ref slots[p[0]], ref slots[p[1]], ref slots[p[2]]); }
                catch (OverflowException) { }
                yield return new(name, inputs, p, result, Values());
            }
        }
    }
}
