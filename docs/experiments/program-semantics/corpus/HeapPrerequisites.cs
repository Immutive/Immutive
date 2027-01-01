using Immutive.SemanticsAnalysis;

// For each rejected declaration ask the same question with an explicit
// hypothesis. Do not include these rows among unconditional successes.
internal sealed class HeapPrerequisites
{
    private int attempted, complete, empty, multiple, singleEntry, replays;

    internal HeapSummary Check(AnalysisSession session, string path, int token, string version,
        string selector, string il, bool entryOnly)
    {
        attempted++;
        var linked = session.AnalyzeHeapAssumingInitializedTypes(selector);
        if (!linked.Complete)
        {
            if (entryOnly) throw new InvalidOperationException("Lost entry-only translation: " + selector);
            Console.Error.WriteLine($"remaining\t{path}\t{token:X8}\t{linked.Reason}");
            return linked;
        }

        var types = linked.RequiredInitializations;
        var effects = linked.AnalyzeEffects();
        if (types.IsEmpty || linked.DefinitionToken != token || linked.Method != selector ||
            types.Any(t => t.Version != version || !linked.Dependencies.Contains(
                new Dependency(t.TypeName + ".cctor", version, EvidenceKind.AssumedInitialization))) ||
            !types.SequenceEqual(effects.RequiredInitializations) || session.AnalyzeHeap(selector).Complete)
            throw new InvalidOperationException("Review linked initialization evidence: " + selector);
        complete++;
        replays += ConditionalSdkChecks.Check(linked);
        if (il == "2A") empty++;
        if (types.Length > 1) multiple++;
        if (entryOnly) singleEntry++;
        Console.Error.WriteLine($"premises\t{path}\t{token:X8}\t{selector}\t{types.Length}\t" +
            $"{effects.NoExternalRead}\t{effects.NoExternalWrite}\t{effects.NoEscape}\t" +
            string.Join(",", types.Select(t => t.TypeName)));
        return linked;
    }

    internal void Report(bool instances)
    {
        Console.Error.WriteLine($"asked={attempted}\tconditional={complete}\tret-only={empty}\t" +
            $"multiple={multiple}\toverlap-with-entry-test={singleEntry}");
        var expected = instances ? (2932, 39, 9, 11, 0) : (758, 17, 5, 6, 7);
        if ((attempted, complete, empty, multiple, singleEntry) != expected || replays != (instances ? 14 : 15))
            throw new InvalidOperationException("Review the conditional coverage and initialization hypotheses");
    }
}
