using System.Reflection;
using System.Text;
using Immutive.Purity;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

public static class Boundaries
{
    private const string Source = """
        using System;
        using System.Linq.Expressions;
        using System.Runtime.CompilerServices;

        public class Row
        {
            private int reads;
            public bool Changes => ++reads > 1;
            public virtual bool Enabled => false;
        }
        public sealed class Derived : Row { public override bool Enabled => true; }
        public static class Rules
        {
            public static volatile int State;
            public static int Clock(int x) => x + Environment.TickCount;
            [MethodImpl(MethodImplOptions.Synchronized)]
            public static int Locked(int x) => x;
            public static bool Dispatch(Row row) => row.Enabled;
            public static bool Getter(Row row) => row.Changes;
            public static int ByRef(ref int x) => ++x;
            public static int Volatile(int x) => x + State;
            private static int Touch() => ++State;
            public static int Hidden(int x) => Touch() + x;
            public static int Twice(int x) => x * 2;
            public static int Divide(int x) => 20 / x;
        }
        public static class Probe
        {
            [ThreadStatic] public static int Hits;
            public static void Run()
            {
                var row = new Row();
                int x = 0;
                _ = Rules.Clock(1);
                if (Rules.Locked(1) != 1 || Rules.ByRef(ref x) != 1 || x != 1 ||
                    Rules.Dispatch(row) || !Rules.Dispatch(new Derived()) ||
                    Rules.Getter(row) || !Rules.Getter(row)) throw new Exception("Dispatch or effect lost");
                Rules.State = 0;
                for (int i = 1; i <= 2; ++i)
                    if (Rules.Hidden(10) != 10+i || Rules.Volatile(20) != 20+i)
                        throw new Exception("Hidden mutation or volatile read lost");
                Expression<Func<int,int>> tree = n => Rules.Twice(n);
                if (tree.Body is not MethodCallExpression call || call.Method.DeclaringType != typeof(Rules))
                    throw new Exception("Expression tree rewritten");

                // One actual call site per rule. The second run on a new
                // thread must have its own cold cache, even for the same key.
                for (int i = 0; i < 2; i++)
                    if (Rules.Twice(7) != 14 || Hits != i) throw new Exception("Cold/warm mismatch");
                int errors = 0;
                foreach (int n in new[] { 4, 0, 0, 4 })
                {
                    try { if (Rules.Divide(n) != 5) throw new Exception("Incorrect quotient"); }
                    catch (DivideByZeroException) when (n == 0) { errors++; }
                }
                if (errors != 2 || Hits != 2) throw new Exception("Failed call displaced a success");
            }
        }
        """;

    public static void Run(MetadataReference[] references)
    {
        var parse = new CSharpParseOptions(LanguageVersion.CSharp14,
            preprocessorSymbols:["FIELD_TRACE","FIELD_SNAPSHOT"])
            .WithFeatures(new Dictionary<string,string> { ["InterceptorsNamespaces"] = "AutoField" });
        var source = CSharpCompilation.Create("BoundaryCases",
            [CSharpSyntaxTree.ParseText(Source, parse, "BoundaryCases.cs", Encoding.UTF8)], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel:OptimizationLevel.Release));
        CSharpGeneratorDriver.Create([new MarkerGenerator().AsSourceGenerator(),new Optimize().AsSourceGenerator()],
            parseOptions:parse).RunGeneratorsAndUpdateCompilation(source,out var target,out var errors);
        if (!errors.IsEmpty) throw new InvalidOperationException(string.Join("\n",errors));
        using var stream = new MemoryStream();
        var result = target.Emit(stream);
        if (!result.Success) throw new InvalidOperationException(string.Join("\n",result.Diagnostics.Take(8)));
        var assembly = Assembly.Load(stream.ToArray());
        var intercepts = assembly.GetType("AutoField.Calls",true)!
            .GetMethods(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)
            .SelectMany(m => m.CustomAttributes)
            .Count(a => a.AttributeType.FullName == "System.Runtime.CompilerServices.InterceptsLocationAttribute");
        if (intercepts != 2) throw new InvalidOperationException($"Expected only Twice and Divide, saw {intercepts} sites");
        var run = assembly.GetType("Probe")!.GetMethod("Run")!.CreateDelegate<Action>();
        run();
        Exception? failure = null;
        var worker = new Thread(() => { try { run(); } catch (Exception e) { failure = e; } });
        worker.Start();
        worker.Join();
        if (failure != null) throw new InvalidOperationException("Worker mismatch",failure);
        Console.WriteLine("Boundaries: 8 excluded cases, 2 intercepted sites, repeated throw and thread isolation passed.");
    }
}
