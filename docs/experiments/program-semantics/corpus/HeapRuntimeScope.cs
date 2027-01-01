using System.Reflection;
using System.Reflection.Metadata;
using Immutive.SemanticsAnalysis;

// Choose the first concrete descendant in TypeDef order independently
// of analyzer success. This survey is the client, not a library default.
internal sealed class HeapRuntimeScope
{
    private readonly Dictionary<string, string> sample = new(StringComparer.Ordinal);
    private readonly HashSet<string> abstractTypes = new(StringComparer.Ordinal);
    private int attempted, replayed, morePremises;

    internal HeapRuntimeScope(MetadataReader md, string ns)
    {
        foreach (var handle in md.TypeDefinitions)
        {
            var type = md.GetTypeDefinition(handle);
            if (!md.StringComparer.Equals(type.Namespace, ns) || HeapScope.ReferenceName(md, type) is not { } name)
                continue;
            if (type.Attributes.HasFlag(TypeAttributes.Abstract)) { abstractTypes.Add(name); continue; }
            while (type.BaseType.Kind == HandleKind.TypeDefinition)
            {
                type = md.GetTypeDefinition((TypeDefinitionHandle)type.BaseType);
                if (HeapScope.ReferenceName(md, type) is { } parent) sample.TryAdd(parent, name);
            }
        }
    }

    internal void Check(AnalysisSession pair, HeapSummary original, string version, IReadOnlyList<HeapField> fields)
    {
        if (!abstractTypes.Contains(original.ResultType!)) return;
        attempted++;
        if (!sample.TryGetValue(original.ResultType!, out var actual) || fields.Count != 1 ||
            fields[0].DeclaringType != original.Parameters[0])
            throw new InvalidOperationException("Review SDK abstract field fixture: " + original.Method);
        var input = new HeapState().Object(1, original.Parameters[0]).Object(2, actual)
            .Field(1, fields[0].Name, HeapValue.Ref(2));
        var enriched = pair.AnalyzeHeapAssumingInitializedTypes(original.Method, runtimeTypes: [actual]);
        var result = enriched.Evaluate(input, HeapValue.Ref(1));
        var location = HeapLocation.Field(1, fields[0].Name);
        if (!enriched.Dependencies.Contains(new(actual, version, EvidenceKind.ImplementationType)) ||
            !original.RequiredInitializations.All(enriched.RequiredInitializations.Contains) ||
            !ReferenceEquals(original, pair.AnalyzeHeapAssumingInitializedTypes(original.Method)) ||
            original.Evaluate(input, HeapValue.Ref(1)).Outcome != HeapOutcome.Unknown ||
            result.Outcome != HeapOutcome.Returned || result.ReturnValue != HeapValue.Ref(2) ||
            !result.ReturnDependencies.SequenceEqual([location]) ||
            result.Effects is not [{ Write: false } read] || read.Location != location)
            throw new InvalidOperationException(enriched.Reason ?? result.Reason ?? original.Method);
        replayed++;
        if (enriched.RequiredInitializations.Length > original.RequiredInitializations.Length) morePremises++;
        Console.Error.WriteLine($"runtime-type\t{original.DefinitionToken:X8}\t{actual}\t" +
            $"{original.RequiredInitializations.Length}\t{enriched.RequiredInitializations.Length}");
    }

    internal void Report()
    {
        Console.Error.WriteLine($"abstract-results={attempted}\treplayed={replayed}\tadditional-premises={morePremises}");
        if ((attempted, replayed, morePremises) != (139, 139, 0)) throw new InvalidOperationException("Review typed getter coverage");
    }
}
