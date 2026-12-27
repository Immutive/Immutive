using Immutive.ValueCollections.Benchmarks;

if (args is not ["--dictionary-diff"])
{
    Console.Error.WriteLine("Use --dictionary-diff. See experiments/DictionaryDiff/README.md.");
    return 1;
}
DictionaryDiffProbe.Run();
return 0;
