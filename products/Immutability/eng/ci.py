"""Verify analyzer contracts on both runtimes and consume one exact package."""
import argparse
from pathlib import Path
import re
import subprocess
import sys
from tempfile import TemporaryDirectory

ROOT = Path(__file__).resolve().parents[1]
PROJECT = "src/Immutive.Immutability"
CONTRACT_GROUPS = [
    (15, 11), (5, 3), (2, 0), (3, 1), (8, 0), (2, 1), (1, 0),
    # Framework collections, nested arguments, shadow types, declarations, external references,
    # compilation isolation, depth and distinct-type limits.
    (32, 19), (9, 8), (1, 1), (12, 10), (12, 11), (1, 1), (4, 3), (14, 1),
    (2, 2), (6, 5), (1, 1),  # Expanding generics, aliased collections and a same-name substitute.
    (7, 5),  # Member paths, partial declarations and the documented repair.
]


def run(root, *cmd):
    proc = subprocess.run(cmd, cwd=root, text=True, stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
    if proc.returncode:
        print(proc.stdout, flush=True)
        proc.check_returncode()
    return proc.stdout.strip()


def git(root, *cmd):
    return run(root, "git", *cmd)


def contracts(root, framework):
    log = run(root, "dotnet", "run", "--project", "tests/Contracts", "--no-restore",
              "-c", "Release", "-f", framework)
    return verify_output(log)


def verify_output(log):
    results = re.findall(r"^PASS ([0-9.]+) types=(\d+) diagnostics=(\d+)", log, re.M)
    if [(int(n), int(c)) for _, n, c in results] != CONTRACT_GROUPS:
        raise RuntimeError(log)
    return results[0][0]


def pack(root, folder):
    stamp = git(root, "log", "-1", "--pretty=%ct")
    run(root, "dotnet", "pack", PROJECT, "-c", "Release", "--no-restore", "-o", str(folder),
        "-p:DeterministicTimestamp=" + stamp)


def check(release_packages=None):
    run(ROOT, "dotnet", "restore", "tests/Contracts")
    for framework in ("net10.0", "net11.0"):
        print("PASS contracts", contracts(ROOT, framework), flush=True)
    if release_packages is not None and sys.platform == "linux":
        return  # Both consumers already verified this exact file in the Linux release job.
    with TemporaryDirectory() as directory:
        feed = release_packages or Path(directory) / "feed"
        if release_packages is None:
            pack(ROOT, feed)
        subprocess.run([sys.executable, "eng/verify_package.py", feed, git(ROOT, "rev-parse", "HEAD"),
                        Path(directory) / "quality.json"], cwd=ROOT, check=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--release-packages", type=Path)
    check(parser.parse_args().release_packages)

    # Temporary PR experiment only, removed before merge.
    if sys.platform == "linux" and len(sys.argv) == 1:
        old = (ROOT / PROJECT / "ImmutabilityAnalyzer.cs").read_text()
        old = old.replace("    private readonly struct Finding(State state, string reason, ITypeSymbol? type = null,\n        ISymbol? head = null, ImmutableStack<ISymbol>? tail = null)\n    {\n        public State Severity { get; } = state;\n        public Finding At(ISymbol step) =>\n            new(Severity, reason, type, step, head is null ? null : (tail ?? ImmutableStack<ISymbol>.Empty).Push(head));\n\n        public string Reason\n        {\n            get\n            {\n                if (type is null) return reason;\n                // A shared generic argument can expand exponentially when formatted.\n                // Keep the member path and reason even when omitting a large type name.\n                var budget = 64;\n                if (!Fits(type, ref budget)) return reason + \" (type name omitted)\";\n                var format = SymbolDisplayFormat.CSharpShortErrorMessageFormat;\n                if (Severity == State.Unknown && type is INamedTypeSymbol { ContainingNamespace: { } ns })\n                {\n                    // Show e.g. Other.Guid instead of suggesting that System.Guid failed.\n                    while (ns.ContainingNamespace is { IsGlobalNamespace: false } parent) ns = parent;\n                    if (!ns.IsGlobalNamespace && ns.Name != \"System\")\n                        format = SymbolDisplayFormat.CSharpErrorMessageFormat;\n                }\n                return reason + \" \" + type.ToDisplayString(format);\n            }\n        }\n\n        private static bool Fits(ITypeSymbol symbol, ref int budget)\n        {\n            if (--budget < 0) return false;\n            if (symbol is IArrayTypeSymbol array) return Fits(array.ElementType, ref budget);\n            if (symbol is IPointerTypeSymbol pointer) return Fits(pointer.PointedAtType, ref budget);\n            if (symbol is not INamedTypeSymbol named) return symbol is not IFunctionPointerTypeSymbol;\n            foreach (var argument in named.TypeArguments)\n                if (!Fits(argument, ref budget)) return false;\n            return named.ContainingType is null || Fits(named.ContainingType, ref budget);\n        }\n\n        private static string Identifier(string name) =>\n            SyntaxFacts.GetKeywordKind(name) == SyntaxKind.None ? name : \"@\" + name;\n\n        public string Path(string root)\n        {\n            if (head is null) return Identifier(root);\n            // A direct field or property needs neither a stack node nor a builder.\n            if (tail is null && head is not ITypeParameterSymbol)\n                return Identifier(root) + \".\" + Identifier(head.Name);\n            var result = new StringBuilder(Identifier(root));\n            Append(head);\n            if (tail is not null)\n                foreach (var step in tail) Append(step);\n            return result.ToString();\n\n            void Append(ISymbol step)\n            {\n                if (step is ITypeParameterSymbol)\n                    result.Append('<').Append(Identifier(step.Name)).Append('>');\n                else\n                    result.Append('.').Append(Identifier(step.Name));\n            }\n        }\n    }\n\n", "    private readonly struct Finding(State state, string reason, ITypeSymbol? type = null,\n        ImmutableStack<ISymbol>? path = null)\n    {\n        public State Severity { get; } = state;\n        public Finding At(ISymbol step) =>\n            new(Severity, reason, type, (path ?? ImmutableStack<ISymbol>.Empty).Push(step));\n\n        public string Reason\n        {\n            get\n            {\n                if (type is null) return reason;\n                // A shared generic argument can expand exponentially when formatted.\n                // Keep the member path and reason even when omitting a large type name.\n                var budget = 64;\n                if (!Fits(type, ref budget)) return reason + \" (type name omitted)\";\n                var format = SymbolDisplayFormat.CSharpShortErrorMessageFormat;\n                if (Severity == State.Unknown && type is INamedTypeSymbol { ContainingNamespace: { } ns })\n                {\n                    // Show e.g. Other.Guid instead of suggesting that System.Guid failed.\n                    while (ns.ContainingNamespace is { IsGlobalNamespace: false } parent) ns = parent;\n                    if (!ns.IsGlobalNamespace && ns.Name != \"System\")\n                        format = SymbolDisplayFormat.CSharpErrorMessageFormat;\n                }\n                return reason + \" \" + type.ToDisplayString(format);\n            }\n        }\n\n        private static bool Fits(ITypeSymbol symbol, ref int budget)\n        {\n            if (--budget < 0) return false;\n            if (symbol is IArrayTypeSymbol array) return Fits(array.ElementType, ref budget);\n            if (symbol is IPointerTypeSymbol pointer) return Fits(pointer.PointedAtType, ref budget);\n            if (symbol is not INamedTypeSymbol named) return symbol is not IFunctionPointerTypeSymbol;\n            foreach (var argument in named.TypeArguments)\n                if (!Fits(argument, ref budget)) return false;\n            return named.ContainingType is null || Fits(named.ContainingType, ref budget);\n        }\n\n        private static string Identifier(string name) =>\n            SyntaxFacts.GetKeywordKind(name) == SyntaxKind.None ? name : \"@\" + name;\n\n        public string Path(string root)\n        {\n            if (path is null) return Identifier(root);\n            var result = new StringBuilder(Identifier(root));\n            foreach (var step in path)\n            {\n                if (step is ITypeParameterSymbol)\n                    result.Append('<').Append(Identifier(step.Name)).Append('>');\n                else\n                    result.Append('.').Append(Identifier(step.Name));\n            }\n            return result.ToString();\n        }\n    }\n\n")
        old = old.replace("        private Finding InspectMembers(INamedTypeSymbol type, int depth, ref Traversal walk, CancellationToken token)\n        {\n            token.ThrowIfCancellationRequested();\n            Finding result = default;\n            if (type.TypeKind != TypeKind.Struct)\n            {\n                if (type.TypeKind != TypeKind.Class) result = new(State.Unknown, \"unverified type\", type);\n                else if (!type.IsSealed) result = new(State.Unknown, \"unsealed class\");\n                else if (type.BaseType?.SpecialType != SpecialType.System_Object)\n                    result = new(State.Unknown, \"non-object base class\");\n            }\n            foreach (var member in type.GetMembers())\n            {\n                token.ThrowIfCancellationRequested();\n                if (member.Kind is not (SymbolKind.Field or SymbolKind.Event)) continue;\n                // Roslyn omits the backing field of a field-like event from GetMembers().\n                if (member is IEventSymbol { IsStatic: false, IsAbstract: false, IsExtern: false,\n                        IsPartialDefinition: false, AddMethod.IsImplicitlyDeclared: true })\n                    return new Finding(State.Mutable, \"field-like event\").At(member);\n                if (member is not IFieldSymbol { IsStatic: false } field) continue;\n                // Resolve the source of a readonly field only for a reported path.\n                var source = field.IsReadOnly ? null : SourceMember(field);\n                Finding child = field switch\n                {\n                    { RefKind: RefKind.Ref } => new(State.Mutable, \"writable ref\"),\n                    { IsReadOnly: false, RefKind: not RefKind.None } => new(State.Mutable, \"rebindable ref readonly\"),\n                    { IsReadOnly: false } when source is IParameterSymbol => new(State.Mutable, \"writable captured parameter\"),\n                    { IsReadOnly: false } when source is IPropertySymbol { SetMethod.IsInitOnly: false } =>\n                        new(State.Mutable, \"settable property\"),\n                    { IsReadOnly: false } when source is IPropertySymbol => new(State.Mutable, \"writable backing field\"),\n                    { IsReadOnly: false } => new(State.Mutable, \"writable field\"),\n                    { RefKind: not RefKind.None } => new(State.Unknown, \"readonly reference\"),\n                    _ => Inspect(field.Type, depth + 1, ref walk, token)\n                };\n                if (child.Severity > result.Severity) result = child.At(source ?? SourceMember(field));\n                if (result.Severity == State.Mutable) break;\n            }\n            return result;\n        }", "        private Finding InspectMembers(INamedTypeSymbol type, int depth, ref Traversal walk, CancellationToken token)\n        {\n            token.ThrowIfCancellationRequested();\n            Finding result = default;\n            if (type.TypeKind != TypeKind.Struct)\n            {\n                if (type.TypeKind != TypeKind.Class) result = new(State.Unknown, \"unverified type\", type);\n                else if (!type.IsSealed) result = new(State.Unknown, \"unsealed class\");\n                else if (type.BaseType?.SpecialType != SpecialType.System_Object)\n                    result = new(State.Unknown, \"non-object base class\");\n            }\n            foreach (var member in type.GetMembers())\n            {\n                token.ThrowIfCancellationRequested();\n                // Roslyn omits the backing field of a field-like event from GetMembers().\n                if (member is IEventSymbol { IsStatic: false, IsAbstract: false, IsExtern: false,\n                        IsPartialDefinition: false, AddMethod.IsImplicitlyDeclared: true })\n                    return new Finding(State.Mutable, \"field-like event\").At(member);\n                if (member is not IFieldSymbol { IsStatic: false } field) continue;\n                // Resolve the source of a readonly field only for a reported path.\n                var source = field.IsReadOnly ? null : SourceMember(field);\n                Finding child = field switch\n                {\n                    { RefKind: RefKind.Ref } => new(State.Mutable, \"writable ref\"),\n                    { IsReadOnly: false, RefKind: not RefKind.None } => new(State.Mutable, \"rebindable ref readonly\"),\n                    { IsReadOnly: false } when source is IParameterSymbol => new(State.Mutable, \"writable captured parameter\"),\n                    { IsReadOnly: false } when source is IPropertySymbol { SetMethod.IsInitOnly: false } =>\n                        new(State.Mutable, \"settable property\"),\n                    { IsReadOnly: false } when source is IPropertySymbol => new(State.Mutable, \"writable backing field\"),\n                    { IsReadOnly: false } => new(State.Mutable, \"writable field\"),\n                    { RefKind: not RefKind.None } => new(State.Unknown, \"readonly reference\"),\n                    _ => Inspect(field.Type, depth + 1, ref walk, token)\n                };\n                if (child.Severity > result.Severity) result = child.At(source ?? SourceMember(field));\n                if (result.Severity == State.Mutable) break;\n            }\n            return result;\n        }")
        folder = ROOT / "tests/Contracts"
        import os
        os.environ["CONTROL73"] = str(ROOT / "control.dll")
        file = ROOT / PROJECT / "ImmutabilityAnalyzer.cs"
        original = file.read_bytes()
        try:
            file.write_text(old)
            subprocess.run(["dotnet","build",PROJECT,"-c","Release","--no-restore","--no-incremental"],cwd=ROOT,check=True)
            dll = ROOT / PROJECT / "bin/Release/netstandard2.0/Immutive.Immutability.Analyzers.dll"
            (ROOT / "control.dll").write_bytes(dll.read_bytes())
        finally:
            file.write_bytes(original)
        subprocess.run(["dotnet","build",PROJECT,"-c","Release","--no-restore","--no-incremental"],cwd=ROOT,check=True)
        program = folder / "Program.cs"
        marker = "var analyzer = new ImmutabilityAnalyzer();"
        program.write_text(program.read_text().replace(marker, marker + "\n" + r'''
if (args.Contains("--pairs"))
{
    const string header = "using System.Collections.Generic; using System.Collections.Immutable; using Immutive.Immutability; ";
    var other = CSharpSyntaxTree.ParseText(header + string.Join("\n", Enumerable.Range(0,999).Select(n =>
        n < 50 ? $"[Immutable] sealed record Batch{n}(ImmutableArray<Team> Teams);" :
        $"[Immutable] sealed record Booking{n}(int Id,double Value);")), path:"Others.cs");
    var team = CSharpSyntaxTree.ParseText(header + "[Immutable] sealed record Team(ImmutableArray<double> Shifts);", path:"Team.cs");
    var model = Generate(compilation.RemoveAllSyntaxTrees().AddSyntaxTrees(other, team));
    var baseline = System.Reflection.Assembly.Load(File.ReadAllBytes(Environment.GetEnvironmentVariable("CONTROL73")!));
    DiagnosticAnalyzer[] versions = [(DiagnosticAnalyzer)Activator.CreateInstance(baseline.GetType(typeof(ImmutabilityAnalyzer).FullName!)!)!, analyzer];
    string[] types = ["double[]","IReadOnlyList<double>","ImmutableArray<double>"];
    string[] Signature(ImmutableArray<Diagnostic> diags) => diags.Select(d =>
        $"{d.Id}:{d.Severity}:{d.Location.SourceTree?.FilePath}:{d.Location.SourceSpan}:{d.GetMessage()}").Order().ToArray();
    for (int round=-4; round<20; round++)
    for (int edit=0; edit<3; ++edit)
    {
        var changed = team.WithChangedText(Microsoft.CodeAnalysis.Text.SourceText.From(header + $"[Immutable] sealed record Team({types[edit]} Shifts);"));
        var prior = model;
        model = model.ReplaceSyntaxTree(team,changed);
        var symbols = model.Assembly.GlobalNamespace.GetTypeMembers().Where(t=>t.Name=="Team" || t.Name.StartsWith("Batch") || t.Name.StartsWith("Booking")).ToArray();
        if (symbols.Length!=1000) throw new Exception("model");
        var options = new AnalyzerOptions([]);
        string[]? expected = null;
        var rows = new string[2];
        var first = (round+edit)&1;
        foreach (var idx in new[]{first,1-first})
        {
            var branch=prior.ReplaceSyntaxTree(team,changed);
            var start=Stopwatch.GetTimestamp();
            var actual = await branch.WithAnalyzers(ImmutableArray.Create(versions[idx])).GetAnalyzerDiagnosticsAsync();
            var ms=Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            var sig=Signature(actual);
            if (actual.Length!=(edit==2?0:51) || actual.Any(d=>d.Id!=(edit==0?"IMM001":"IMM002")) ||
                expected!=null && !expected.SequenceEqual(sig)) throw new Exception("diagnosis");
            expected=sig;
            var rules = versions[idx].GetType().GetNestedType("Rules",System.Reflection.BindingFlags.NonPublic)!;
            var target = Activator.CreateInstance(rules, model, model.Assembly.GetTypeByMetadataName("Immutive.Immutability.ImmutableAttribute"));
            var analyze=rules.GetMethod("Analyze")!.CreateDelegate<Action<SymbolAnalysisContext>>(target);
            var captured = ImmutableArray.CreateBuilder<Diagnostic>();
#pragma warning disable CS0618
            var contexts = symbols.Select(s=>new SymbolAnalysisContext(s,model,options,captured.Add,_=>true,CancellationToken.None)).ToArray();
#pragma warning restore CS0618
            void Batch(){captured.Clear();foreach(var context in contexts) analyze(context);}
            Batch();
            if(!Signature(captured.ToImmutable()).SequenceEqual(sig)) throw new Exception("callback");
            var bytes=GC.GetAllocatedBytesForCurrentThread();
            start=Stopwatch.GetTimestamp();
            for(int rep=0;rep<12;rep++) Batch();
            var elapsed=Stopwatch.GetElapsedTime(start).TotalMilliseconds/12;
            bytes=(GC.GetAllocatedBytesForCurrentThread()-bytes)/12;
            rows[idx]=$"{ms:F4},{elapsed:F5},{bytes}";
        }
        if(round>=0) Console.WriteLine($"PAIR,{round},{edit},{first},{rows[0]},{rows[1]}");
        team=changed;
    }
    return;
}
'''))
        subprocess.run(["dotnet","run","--project","tests/Contracts","--no-restore","-c","Release","-f","net11.0","--","--pairs"],cwd=ROOT,check=True)
