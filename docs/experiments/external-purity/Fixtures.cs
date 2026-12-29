using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using System.Reflection;
using System.Runtime.Loader;

// Build the two external assemblies ourselves. The experiment never accepts other binaries.
sealed class Fixtures
{
    readonly Dictionary<string, byte[]> compiled = new();

    byte[] Build(string assembly, string code, byte[]? reference = null)
    {
        if (compiled.TryGetValue(code, out var bytes)) return bytes;
        var refs = new List<MetadataReference> { MetadataReference.CreateFromFile(typeof(object).Assembly.Location) };
        if (reference != null) refs.Add(MetadataReference.CreateFromImage(reference));
        var compilation = CSharpCompilation.Create(assembly, [CSharpSyntaxTree.ParseText(code)], refs,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,
                deterministic: true, optimizationLevel: OptimizationLevel.Release));
        using var output = new MemoryStream();
        var result = compilation.Emit(output);
        if (!result.Success) throw new Exception(string.Join("\n", result.Diagnostics));
        return compiled[code] = output.ToArray();
    }

    public Snapshot Make(string price, string read = "8", string initializer = "", int peer = 1,
        bool missing = false)
    {
        var rates = Build("Rates", $$"""
            public static class State { public static int Rate, Calls; }
            public static class Provider
            {
                {{initializer}}
                public static int Read(int x) => {{read}};
                public static int Other(int x) => State.Rate;
            }
            """);
        // One actual call graph and 15 independent entries in the same assembly.
        var peers = string.Join("\n", Enumerable.Range(1, 15).Select(i =>
            $"public static int P{i:D2}(int x) => {(i == 1 ? peer : i)};"));
        var pricing = Build("Pricing", $$"""
            public static class Rules
            {
                public static int Price(int x) => {{price}};
                {{peers}}
            }
            """, rates);
        return new Snapshot(pricing, missing ? null : rates);
    }
}

sealed class Snapshot : IDisposable
{
    readonly AssemblyLoadContext context = new(null, isCollectible: true);
    readonly Assembly? rates;
    public readonly MethodInfo[] Roots;
    public readonly byte[] Pricing;
    public readonly byte[]? Rates;

    public Snapshot(byte[] pricing, byte[]? provider)
    {
        Pricing = pricing;
        Rates = provider;
        if (provider != null) rates = context.LoadFromStream(new MemoryStream(provider));
        var rules = context.LoadFromStream(new MemoryStream(pricing)).GetType("Rules", true)!;
        Roots = rules.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly);
        if (Roots.Length != 16 || Roots[0].Name != "Price") throw new Exception("Unexpected entry order");
    }

    public MethodInfo? Target(MethodInfo caller, byte[] il)
    {
        if (rates == null || caller.Module.Assembly != Roots[0].Module.Assembly) return null;
        var target = caller.Module.ResolveMethod(BitConverter.ToInt32(il, 2)) as MethodInfo;
        return target?.Module.Assembly == rates ? target : null;
    }

    public string Witness()
    {
        if (rates == null) return "missing";
        var state = rates.GetType("State", true)!;
        var price = Roots[0].CreateDelegate<Func<int, int>>();
        string Run(int rate)
        {
            state.GetField("Rate")!.SetValue(null, rate);
            try { return price(0).ToString(); }
            catch (DivideByZeroException) { return "throw"; }
        }
        return $"{Run(8)}/{Run(11)}/{state.GetField("Calls")!.GetValue(null)}";
    }

    public void Dispose() => context.Unload();
}
