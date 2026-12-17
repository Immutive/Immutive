using Workflows;

var examples = new Dictionary<string, Func<int, string>>(StringComparer.OrdinalIgnoreCase)
{
    ["explore"] = Explore.Run,
    ["import"] = Import.Run,
    ["rules"] = Rules.Run,
    ["catalog"] = Catalog.Run,
    ["metadata"] = Metadata.Run,
    ["preview"] = Preview.Run,
    ["translation"] = Translation.Run,
    ["pricing"] = Pricing.Run,
    ["inventory"] = Inventory.Run,
    ["audit"] = Audit.Run,
    ["localization"] = Localization.Run,
    ["export"] = Export.Run
};

if (args is ["--check"])
{
    foreach (var (name, run) in examples)
    {
        var first = run(7);
        bool changed = false;
        for (int n = 1; n <= 99; n++)
        {
            var value = run(n);
            if (string.IsNullOrWhiteSpace(value))
                throw new InvalidOperationException($"{name}({n}) returned no result.");
            changed |= value != first;
        }
        if (!changed || first != run(7))
            throw new InvalidOperationException($"Check input and repeatability for {name}.");
        Console.WriteLine($"{name}(7) · {first}");
    }
    return 0;
}

if (args is [var key, var number] && examples.TryGetValue(key, out var example) &&
    int.TryParse(number, out int input) && input is >= 1 and <= 99)
{
    Console.WriteLine(example(input));
    return 0;
}
Console.Error.WriteLine($"Usage: Workflows <{string.Join('|', examples.Keys)}> <1..99>");
return 1;
