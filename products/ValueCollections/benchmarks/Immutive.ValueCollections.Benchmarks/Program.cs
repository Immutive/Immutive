using Immutive.ValueCollections.Benchmarks;

try
{
    if (args.Length == 0 || args is ["--smoke"])
        Smoke.Run();
    else if (args is ["--dictionary-diff"])
        DictionaryDiffProbe.Run();
    else if (args[0] == "--retained")
        RetainedMemory.Run(args);
    else
        throw new ArgumentException("Use --smoke, --dictionary-diff or --retained; see benchmarks/README.md.");
    return 0;
}
catch (Exception error)
{
    Console.Error.WriteLine(error);
    return 1;
}
