using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

// Input only. Calibration and regression have separate expectations.
internal static class StorageInputs
{
    internal const string Code = """
        class Cell
        {
            public int N;
            public int Load() => N;
            public virtual int Open() => N;
        }
        class Child : Cell { public int BaseCall() => base.Open(); }
        struct Pair { public int X; public Pair(int n) { X = n; } }
        static class Ops
        {
            static int total;
            static int Local(int n) { int v = n + 1; n = v + 2; return n; }
            static int Get(Cell c) => c.N;
            static void Put(Cell c) { c.N = 1; }
            static int Fetch() => total;
            static void Save(int n) { total = n; }
            static int Length(int[] a) => a.Length;
            static int At(int[] a, int i) => a[i];
            static void Set(int[] a) { a[0] = 2; }
            static int Peek(ref int x) => x;
            static void Poke(ref int x) { x = 3; }
            static ref int FieldRef(Cell c) => ref c.N;
            static ref int ElementRef(int[] a) => ref a[0];
            static object Box(int x) => x;
            static int[] Allocate(int n) => new int[n];
            static int BeforeOverflow(Cell c, int n) { c.N = n; return checked(n + 1); }
            static int Invoke(Cell c) => c.Load();
            static void Copy(Cell c) => Put(c);
            static Pair Make(int n) => new Pair(n);
            static void Loop(Cell c, int n) { while (n > 0) { c.N++; n--; } }
            static int Pure(int n) => n <= 0 ? 0 : Pure(n - 1);
            static int Left(int n) { if (n == 0) return total; return Right(n - 1); }
            static int Right(int n) { if (n == 0) { total = 1; return n; } return Left(n - 1); }
            static int Virtual(Cell c) => c.Open();
            static int External(int x) => System.Math.Abs(x);
            static int ReadFirst(Cell c) { int old = c.N; c.N = c.Open(); return old; }
            static int WriteFirst(Cell c) { c.N = 4; return c.Open() + c.N; }
            static void After(Cell c) { c.N = c.Open(); }
            static void Wrapped(Cell c) { c.N = Virtual(c); }
            static int Bypass(Cell c, int n) { if (n == 0) return c.Open(); c.N = 5; return c.N; }
            static int Handler(Cell c, int n)
            {
                try { return checked(n + 1) + c.Open(); }
                catch (System.OverflowException) { c.N = 6; return n; }
            }
        }
        """;

    internal static byte[] Emit(string code, OptimizationLevel level)
    {
        var source = CSharpCompilation.Create("Storage", [CSharpSyntaxTree.ParseText(code)],
            [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: level, deterministic: true));
        using var stream = new MemoryStream();
        var result = source.Emit(stream);
        if (!result.Success) throw new InvalidOperationException(string.Join(Environment.NewLine, result.Diagnostics));
        return stream.ToArray();
    }
}
