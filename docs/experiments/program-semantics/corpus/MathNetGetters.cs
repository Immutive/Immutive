using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using Immutive.SemanticsAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

internal static class MathNetGetters
{
    // Select the same declarations on both sides. Require an actual source
    // property in the measured files, excluding binding-only context.
    internal static void Compare(CSharpCompilation compilation, int measured, byte[] image)
    {
        string version = Convert.ToHexStringLower(SHA256.HashData(image));
        if (version != "cfa23b035149aeab742f89202e316955cc770d6387a5f0f872335dc8f310522a")
            throw new InvalidDataException("Review Math.NET implementation image");
        using var pe = new PEReader(new MemoryStream(image));
        var md = pe.GetMetadataReader();
        var source = new AnalysisSession(compilation);
        var implementation = new AnalysisSession(implementation: image);
        var trees = compilation.SyntaxTrees.Take(measured).ToHashSet();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        int excluded = 0, cs = 0, il = 0, conditional = 0, both = 0, csPaths = 0, ilPaths = 0;
        Console.WriteLine("token\tkey\tmodel\tstatus\tno-read\tno-write\tno-escape\tpath\tassumed-initializations");
        foreach (var (handle, key) in HeapGetterScope.Select(md))
        {
            var method = md.GetMethodDefinition(handle);
            var type = md.GetTypeDefinition(method.GetDeclaringType());
            var owner = compilation.Assembly.GetTypeByMetadataName(HeapScope.ReferenceName(md, type)!);
            var property = owner?.GetMembers().OfType<IPropertySymbol>().SingleOrDefault(p =>
                p.GetMethod is { Parameters.IsEmpty: true } getter && md.StringComparer.Equals(method.Name, getter.MetadataName));
            if (property == null || !property.DeclaringSyntaxReferences.Any(r => trees.Contains(r.SyntaxTree)))
            {
                excluded++;
                continue;
            }
            if (!seen.Add(key)) throw new InvalidDataException("Duplicate getter " + key);
            int token = MetadataTokens.GetToken(handle);
            var a = source.AnalyzeHeap(key);
            var first = implementation.AnalyzeHeap(key);
            var b = first.Complete ? first : implementation.AnalyzeHeapAssumingInitializedTypes(key);
            if (a.Complete && (a.Method != key || a.Model != HeapModel.CSharp) ||
                b.Complete && (b.DefinitionToken != token || first.Complete != b.RequiredInitializations.IsEmpty ||
                    !b.Dependencies.Contains(new(key, version, EvidenceKind.IL))))
                throw new InvalidDataException("Getter binding " + key);
            if (a.Complete) cs++;
            if (first.Complete) il++;
            else if (b.Complete) conditional++;
            if (a.Complete && first.Complete) both++;
            if (Report(a)) csPaths++;
            if (Report(b)) ilPaths++;

            bool Report(HeapSummary summary)
            {
                string status = summary.Reason ?? (summary.RequiredInitializations.IsEmpty ? "default" : "conditional");
                string row = $"{token:X8}\t{key}\t{summary.Model}\t{status}";
                if (!summary.Complete) { Console.WriteLine(row + "\t-\t-\t-\t-\t-"); return false; }
                var effects = summary.AnalyzeEffects();
                if (effects.NoExternalWrite != Verdict.Proved || effects.NoEscape != Verdict.Proved)
                    throw new InvalidDataException("Review getter effects " + key);
                var paths = summary.AnalyzeReadPaths();
                string types = string.Join(",", summary.RequiredInitializations.Select(t => t.TypeName));
                Console.WriteLine(row + $"\t{effects.NoExternalRead}\t{effects.NoExternalWrite}\t{effects.NoEscape}" +
                    $"\t{paths.Reason ?? "complete"}\t{types}");
                return paths.Complete;
            }
        }
        Console.Error.WriteLine($"selected={seen.Count} excluded={excluded} source={cs} il={il} conditional={conditional}" +
            $" both-default={both} source-paths={csPaths} il-paths={ilPaths}");
        if ((seen.Count, excluded, cs, il, conditional, both, csPaths, ilPaths) != (345, 0, 26, 61, 1, 26, 25, 61))
            throw new InvalidDataException("Review Math.NET getter scope and results");
    }
}
