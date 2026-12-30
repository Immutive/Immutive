using System.Collections.Immutable;
using Immutive.Purity;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

internal static class UseObligations
{
    public static async Task Run(PortableExecutableReference[] framework, ImmutableArray<DiagnosticAnalyzer> analyzers)
    {
        var baseline = CSharpCompilation.Create("UseObligations", references: framework,
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        const string effect = "PURE001", risk = "PURE002", unknown = "PURE003";
        int passed = 0;
        const string fallback = """
            abstract class Rules<T> {
                int state;
                [Pure] public IResult? Lookup(IQuery item, Mutable policy, Func<T, IResult>? select = null) => null;
            }
            """;
        await Check("no data leaves the fallback", fallback);
        await Check("one return", fallback.Replace("=> null;", "{ return null; }"));
        await Check("nullable class", fallback.Replace("IResult? Lookup", "Mutable? Lookup"));
        await Check("implicit conversion to object", fallback.Replace("IResult? Lookup", "object? Lookup"));
        await Check("no nullability promise", fallback.Replace("IResult? Lookup", "IResult Lookup"), unknown);
        await Check("caller supplies ref", fallback.Replace("IQuery item", "ref IQuery item"), unknown);
        await Check("virtual dispatch", fallback.Replace("public IResult?", "public virtual IResult?"), unknown);
        await Check("instance value escapes", fallback.Replace("=> null;", "=> policy;"), unknown);
        await Check("possible escape", fallback.Replace("=> null;", "=> item is null ? null : policy;"), unknown);
        await Check("conversion operator", """
            sealed class Token {
                public static implicit operator Token?(Mutable obj) { State.Reads++; return null; }
                [Pure] static Token? Get(Mutable value) => value;
            }
            """, unknown);
        await Check("unsafe type initialization", fallback.Replace("int state;", "static int seed = Environment.TickCount;"), unknown);
        await Check("synchronized", fallback.Replace("[Pure]", "[Pure, System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)]"), unknown);
        await Check("not a null literal", fallback.Replace("=> null;", "=> State.Active;"), unknown);
        await Check("write and return", fallback.Replace("=> null;", "{ State.Reads++; return null; }"), unknown);
        await Check("deferred computation", fallback.Replace("IResult? Lookup", "Func<int>? Lookup"), unknown);
        await Check("clock despite null", """
            static class C { [Pure] static Mutable? None() { State.Reads++; return null; } }
            """, effect);
        await Check("clock in argument", """
            static class C {
                static IResult? None(int n) => null;
                [Pure] static void F() { None(Environment.TickCount); }
            }
            """, effect);
        await Check("read through absence", """
            static class C {
                static Mutable? None() => null;
                [Pure] static int F() => None()!.Code;
            }
            """, risk);
        await Check("impure boundary", """
            static class C {
                [Impure] static Mutable? None() => null;
                [Pure] static void F() { None(); }
            }
            """, effect);

        const string classify = """
            static class Cases {
                [Pure] static int Code(Event e) => e switch {
                    Created => 1, Deleted => 2, _ => throw new InvalidOperationException("missing")
                };
            }
            """;
        await Check("sealed record cases", classify, risk);
        await Check("fallback", classify.Replace("throw new InvalidOperationException(\"missing\")", "0"));
        await Check("nonexhaustive", classify.Replace(", _ => throw new InvalidOperationException(\"missing\")", ""), risk);
        await Check("guard clock", classify.Replace("Created =>", "Created when Environment.TickCount > 0 =>"), effect);
        await Check("branch clock", classify.Replace("Deleted => 2", "Deleted => Environment.TickCount"), effect);
        await Check("interface pattern", classify.Replace("Created =>", "IQuery =>"), unknown);
        await Check("nonsealed", classify.Replace("Created =>", "Other =>"), unknown);
        await Check("property pattern", classify.Replace("Created =>", "Created { Counter: 1 } =>"), effect);
        await Check("binding", classify.Replace("Created => 1", "Created x => x.Counter"), effect);
        await Check("property binding stays restricted", classify.Replace("Created =>", "Created { Version: 1 } =>"), unknown);
        await Check("guard input method", classify.Replace("Created =>", "Created when e.GetHashCode() > 0 =>"), unknown);
        await Check("deconstruction", classify.Replace("Created =>", "Created(0, _) =>"), unknown);
        Console.WriteLine($"PASS Purity input and result use ({passed} cases)");

        async Task Check(string name, string source, string? expected = null)
        {
            var code = $$"""
                using System;
                using Immutive.Purity;
                interface IQuery { }
                interface IResult { }
                sealed class Mutable : IResult { public int Code => 42; public int Other { get; set; } }
                static class State { public static int Reads; public static Mutable? Active; }
                abstract record Event;
                sealed record Created : Event {
                    public int Counter => Environment.TickCount;
                    public int Version => 1;
                    public void Deconstruct(out int a, out int b) { a = Environment.TickCount; b = 0; }
                }
                sealed record Deleted : Event;
                record Other : Event;
                {{source}}
                """;
            var input = baseline.AddSyntaxTrees(CSharpSyntaxTree.ParseText(code, path: "UseObligations.cs"));
            CSharpGeneratorDriver.Create(new MarkerGenerator()).RunGeneratorsAndUpdateCompilation(input, out var output, out var generated);
            var errors = output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).Concat(generated).ToArray();
            if (errors.Length != 0) throw new Exception($"{name} compiler error {string.Join(", ", errors.AsEnumerable())}");
            var results = await output.WithAnalyzers(analyzers).GetAnalyzerDiagnosticsAsync();
            if (results.Length != (expected == null ? 0 : 1) || expected != null && results[0].Id != expected)
                throw new Exception($"{name} expected {expected ?? "clean"}, got [{string.Join(", ", results)}]");
            passed++;
        }
    }
}
