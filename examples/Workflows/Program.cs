using System.Globalization;
using System.Text.Json;
using Workflows;

// A copied Playground command reproduces the page language on any machine.
// 端末の設定が違っても、Playground からコピーしたコマンドはページと同じ言語で動く。
if (args is [_, _, "en-US" or "ja-JP"] && args[0] != "--check")
{
    CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(args[2]);
    args = args[..2];
}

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
    ["export"] = Export.Run,
    ["restock"] = Restock.Run,
    ["changes"] = Changes.Run
};

if (args is ["--check"] or ["--check", { Length: > 0 }])
{
    var results = new Dictionary<string, Dictionary<string, string[]>>();
    foreach (string culture in new[] { "en-US", "ja-JP" })
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        var workflows = results[culture] = new();
        foreach (var (name, run) in examples)
        {
            var first = run(7);
            bool changed = false;
            var values = new string[99];
            for (int n = 1; n <= values.Length; n++)
            {
                var value = run(n);
                if (string.IsNullOrWhiteSpace(value))
                    throw new InvalidOperationException($"{culture} · {name}({n}) returned no result.");
                changed |= value != first;
                values[n - 1] = value.ReplaceLineEndings("\n");
            }
            if (!changed || first != run(7))
                throw new InvalidOperationException($"Check input and repeatability for {culture} · {name}.");
            workflows.Add(name, values);
            Console.WriteLine($"{culture} · {name}(7) · {first}");
        }
    }
    if (args is ["--check", var path])
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        using var output = File.Create(path);
        JsonSerializer.Serialize(output, results);
    }
    return 0;
}

if (args is [var key, var number] && examples.TryGetValue(key, out var example) &&
    int.TryParse(number, out int input) && input is >= 1 and <= 99)
{
    Console.WriteLine(example(input));
    return 0;
}
Console.Error.WriteLine($"Usage: Workflows <{string.Join('|', examples.Keys)}> <1..99> [en-US|ja-JP] | --check [output.json]");
return 1;
