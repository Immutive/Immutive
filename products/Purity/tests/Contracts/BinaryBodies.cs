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
        const string forward = "public static int S(int n) => Other(n);";
        Test(forward + "static int Other(int n) => n;", "within-subset");
        Test(forward + "internal static int Other(int n) => n + 1;", "within-subset");
        Test(forward + "public static int Other(int n) => Next(n) + Next(n); static int Next(int n) => n * 2;", "within-subset");
        Test("public static string S(bool x) => Name(x); static string Name(bool x) => x ? \"on\" : \"off\";", "within-subset");
        Test("public static int S(int x) => x + Factor(); static int Factor() => 2;", "within-subset");
        Test(forward + "static int Other(int n) => n; static long Other(long n) => System.Environment.TickCount;", "within-subset");
        Test(forward + "static int Other(int n) => System.Environment.TickCount; static long Other(long n) => n;", "operation");
        Test(forward + "static int Other(int n) => n + System.Environment.TickCount;", "operation");
        Test(forward + "static int Other(int n) => Next(n); static int Next(int n) => System.Environment.TickCount;", "operation");
        Test(forward + "static int Other(int n) => S(n);", "operation");
        Test(forward + "static int Other(int n) => Other(n);", "operation");
        Test(forward + "static int Other<T>(T n) => 1;", "operation");
        Test(forward + "static int Other(int n) => checked(n + 1);", "operation");
        Test(forward + "static int Other(int n) => 1 / n;", "operation");
        Test(forward + "[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)]" +
            "static int Other(int n) => n;", "operation");
        Test(forward + "static int Other(int n) => n; static X() { }", "initializer");
        Test("public static int S(int n) => Price.Double(n); static class Price { public static int Double(int n) => 2 * n; }", "operation");
        Test("public static int S(int n) => (n == 1) ? n : Read(n); static int Read(int n) => System.Environment.TickCount;", "operation");
        Test(Chain(8), "within-subset");
        Test(Chain(9), "operation");
        Test(Repeated(32), "within-subset");
        Test(Repeated(33), "operation");
        Test("public static int S(int n) { while (n > 0) n--; return n; }", "operation");
        Test(twice + "public static long S(long n) => n;", "method");
        Test(field + "static X() => Value = System.Environment.TickCount;" + twice, "initializer");
        Test("[System.Runtime.CompilerServices.ModuleInitializer] internal static void Init() {}" + twice, "initializer");
        Test("[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)]" + twice, "method");
        const string slot = "static readonly Marker Empty = new Marker();";
        const string marker = "sealed class Marker { }";
        Test(slot + marker + twice, "within-subset");
        Test(slot + marker + forward + "static int Other(int n) => n * 2;", "within-subset");
        Test(slot + marker + "public static int S(int n) => Empty.GetHashCode();", "operation");
        Test(slot.Replace("readonly ", "") + marker + twice, "initializer");
        Test(slot + "sealed class Marker { public Marker() { _ = System.Environment.TickCount; } }" + twice, "initializer");
        Test(slot + "sealed class Marker { static Marker() { _ = System.Environment.TickCount; } }" + twice, "initializer");
        Test(slot + "sealed class Marker { ~Marker() { _ = System.Environment.TickCount; } }" + twice, "initializer");
        Test(slot + "sealed class Marker { public int Field; }" + twice, "initializer");
        Test(slot + "sealed class Marker : Base { } class Base { protected Base() { _ = System.Environment.TickCount; } }" +
            twice, "initializer");
        Test(slot + marker + "static X() { }" + twice, "initializer");
        Test(slot + marker + "static readonly int Clock = System.Environment.TickCount;" + twice, "initializer");
        Test(slot + marker + "[System.Runtime.CompilerServices.ModuleInitializer] internal static void Init() {}" + twice, "initializer");
        Test(twice, "reference", reference: true);
        Test(twice, "within-subset");
        Console.WriteLine($"PASS DLL body controls={count}");

        static string Chain(int depth) => "public static int S(int n) => Fn1(n);" +
            string.Concat(Enumerable.Range(1, depth - 1).Select(i => $"static int Fn{i}(int n) => Fn{i + 1}(n);")) +
            $"static int Fn{depth}(int n) => n;";

        static string Repeated(int count) => "public static int S(int n) => " +
            string.Join(" + ", Enumerable.Repeat("Other(n)", count)) + "; static int Other(int n) => n;";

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
