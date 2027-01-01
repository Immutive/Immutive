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
            var sourceReads = Report(a);
            var ilReads = Report(b);
            if (sourceReads?.Complete == true) csPaths++;
            if (ilReads?.Complete == true) ilPaths++;
            if (sourceReads != null && ilReads != null && first.Complete)
            {
                both++;
                ComparePaths(sourceReads, ilReads);
            }

            HeapReadSummary? Report(HeapSummary summary)
            {
                string status = summary.Reason ?? (summary.RequiredInitializations.IsEmpty ? "default" : "conditional");
                string row = $"{token:X8}\t{key}\t{summary.Model}\t{status}";
                if (!summary.Complete) { Console.WriteLine(row + "\t-\t-\t-\t-\t-"); return null; }
                var effects = summary.AnalyzeEffects();
                if (effects.NoExternalWrite != Verdict.Proved || effects.NoEscape != Verdict.Proved)
                    throw new InvalidDataException("Review getter effects " + key);
                var paths = summary.AnalyzeReadPaths();
                string types = string.Join(",", summary.RequiredInitializations.Select(t => t.TypeName));
                Console.WriteLine(row + $"\t{effects.NoExternalRead}\t{effects.NoExternalWrite}\t{effects.NoEscape}" +
                    $"\t{paths.Reason ?? "complete"}\t{types}");
                return paths;
            }
        }
        CheckOrder(source);
        CheckOrder(implementation);
        CheckInterval(source);
        CheckInterval(implementation);
        Console.Error.WriteLine($"selected={seen.Count} excluded={excluded} source={cs} il={il} conditional={conditional}" +
            $" both-default={both} source-paths={csPaths} il-paths={ilPaths}");
        if ((seen.Count, excluded, cs, il, conditional, both, csPaths, ilPaths) != (345, 0, 191, 192, 5, 191, 190, 196))
            throw new InvalidDataException("Review Math.NET getter scope and results");
    }

    // Compare field declarations and guards, not source spans with IL offsets.
    private static void ComparePaths(HeapReadSummary a, HeapReadSummary b)
    {
        static bool Same(HeapPath x, HeapPath y) =>
            x.Argument == y.Argument && x.Fields.SequenceEqual(y.Fields);
        if (a.Subject.ResultType != b.Subject.ResultType || a.Complete != b.Complete)
            throw new InvalidDataException(a.Method);
        if (!a.Complete) return;
        if (!Same(a.ReturnPath, b.ReturnPath) || a.Reads.Length != b.Reads.Length ||
            a.Conditions.Length != b.Conditions.Length ||
            a.Reads.Zip(b.Reads).Any(p => !Same(p.First.Path, p.Second.Path)) ||
            a.Conditions.Zip(b.Conditions).Any(p => !Same(p.First.Path, p.Second.Path) ||
                p.First.ReadsBefore != p.Second.ReadsBefore || p.First.TargetType != p.Second.TargetType))
            throw new InvalidDataException("Getter projections differ " + a.Method);
    }

    // GaussLegendreRule.cs:92,97 return different fields of the same object.
    // Reaching the second read requires scalar semantics for point evaluation.
    private static void CheckInterval(AnalysisSession session)
    {
        const string owner = "MathNet.Numerics.Integration.GaussLegendreRule";
        const string point = "MathNet.Numerics.Integration.GaussRule.GaussPoint";
        const string link = "_gaussLegendrePoint";
        var input = new HeapState().Object(1, owner).Object(2, point).Field(1, link, HeapValue.Ref(2));
        foreach (string name in new[] { "IntervalBegin", "IntervalEnd" })
        {
            var getter = session.AnalyzeHeap($"{owner}.get_{name}(this {owner})");
            var paths = getter.AnalyzeReadPaths();
            var first = new HeapField(owner, link);
            var second = new HeapField(point, $"<{name}>k__BackingField");
            var fault = getter.Evaluate(input.Field(1, link, HeapValue.Null), HeapValue.Ref(1));
            if (getter.ResultType != "double" || !paths.Complete || paths.Reads.Length != 2 ||
                !paths.ReturnPath.Fields.SequenceEqual([first, second]) ||
                paths.Conditions is not [{ ReadsBefore: 0 }, { ReadsBefore: 1 }] ||
                fault.Exception != nameof(NullReferenceException) ||
                fault.Effects is not [var read] || read.Location != HeapLocation.Field(1, link) ||
                getter.Evaluate(input, HeapValue.Ref(1)).Outcome != HeapOutcome.Unknown)
                throw new InvalidDataException(paths.Reason ?? getter.Method);
        }
    }

    // GaussKronrodRule.cs:51 delegates to GaussPointPair.cs:8.
    // Distinguish the two stored orders and both null checks.
    private static void CheckOrder(AnalysisSession session)
    {
        const string owner = "MathNet.Numerics.Integration.GaussKronrodRule";
        const string pair = "MathNet.Numerics.Integration.GaussRule.GaussPointPair";
        const string link = "_gaussKronrodPoint", field = "<Order>k__BackingField";
        var getter = session.AnalyzeHeap($"{owner}.get_Order(this {owner})");
        var input = new HeapState().Object(1, owner).Object(2, pair)
            .Field(1, link, HeapValue.Ref(2)).Field(2, field, HeapValue.Int(15))
            .Field(2, "<SecondOrder>k__BackingField", HeapValue.Int(7));
        var value = getter.Evaluate(input, HeapValue.Ref(1));
        var fault = getter.Evaluate(input.Field(1, link, HeapValue.Null), HeapValue.Ref(1));
        var first = HeapLocation.Field(1, link);
        var second = HeapLocation.Field(2, field);
        if (value.ReturnValue != HeapValue.Int(15) || !value.ReturnDependencies.SequenceEqual([second]) ||
            !value.Effects.Select(e => e.Location).SequenceEqual([first, second]) ||
            fault.Exception != nameof(NullReferenceException) || fault.Effects is not [var read] || read.Location != first ||
            getter.Evaluate(input, HeapValue.Null) is not { Exception: nameof(NullReferenceException), Effects.IsEmpty: true })
            throw new InvalidDataException(value.Reason ?? getter.Method);
    }
}
