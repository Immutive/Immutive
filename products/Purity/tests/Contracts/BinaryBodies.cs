using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;
using System.Collections.Immutable;

internal static class BinaryBodies
{
    public static void Run(PortableExecutableReference[] references)
    {
        const string twice = "public static int S(int n) => n * 2;";
        const string field = "public static int Value;";
        int count = 0;
        Test(twice, "within-subset");
        Test("public static string S(bool x) => x ? \"true\" : \"false\";", "within-subset");
        Test("public static long S(long x, long y) => x - y;", "within-subset");
        Test("public static int S(int n) => n + System.Environment.TickCount;", "operation");
        Test(field + "public static int S(bool b) => b ? 1 : Value;", "operation");
        Test(field + "public static int S(int n) => Value = n;", "operation");
        Test("public static int S(int n) => checked(n + 1);", "operation");
        Test("public static int S(int n) => 1 / n;", "operation");
        Test("public static int S(ref int n) => n;", "signature");
        Test("public static int S<T>(int n) => n;", "method");
        Test("public static int S(object x) => 0;", "signature");
        Test("public static int S(int n) => Other(n); static int Other(int n) => n;", "operation");
        Test("public static int S(int n) { while (n > 0) n--; return n; }", "operation");
        Test(twice + "public static long S(long n) => n;", "method");
        Test(field + "static X() => Value = System.Environment.TickCount;" + twice, "initializer");
        Test("[System.Runtime.CompilerServices.ModuleInitializer] internal static void Init() {}" + twice, "initializer");
        Test("[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)]" + twice, "method");
        Test(twice, "reference", reference: true);
        Test(twice, "within-subset");
        Console.WriteLine($"PASS DLL body controls={count}");

        void Test(string member, string expected, bool reference = false)
        {
            // Same producer identity, including after a body change.
            var source = "namespace Probe; public static class X { " + member + " }";
            var compilation = CSharpCompilation.Create("Rules", [CSharpSyntaxTree.ParseText(source)], references,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Release));
            using var stream = new MemoryStream();
            var result = compilation.Emit(stream, options: new EmitOptions(metadataOnly: reference, includePrivateMembers: !reference));
            if (!result.Success) throw new Exception(string.Join(", ", result.Diagnostics));
            var image = ImmutableArray.Create(stream.ToArray());
            var actual = LeafBody.Inspect(image, "Probe.X", "S");
            if (actual != expected) throw new Exception($"{member} expected {expected}, got {actual}");
            count++;
        }
    }
}

// Inspect the emitted test assembly through the same CLI a user runs.
public static class DisplayFixture
{
    public static string Pressed(bool active) => active ? "true" : "false";
    public static int ReadClock() => Environment.TickCount;
}
