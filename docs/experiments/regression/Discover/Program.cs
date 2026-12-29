using System.Globalization;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
if (args is ["bench"])
{
    Cost.Run();
    return;
}
bool extended = args is ["emit", _, "extended"];
if (args is not ([] or ["emit", _]) && !extended)
    throw new ArgumentException("Use emit PATH [extended] or bench.");
var corpus = Corpus.Build(extended ? Corpus.Extended : Corpus.Known);
var selected = corpus.Select();
Console.WriteLine($"valid={corpus.Words.Length} one-sided={corpus.OneSided}");
foreach (var row in corpus.Words.GroupBy(c => c.Mask).OrderBy(g => g.Key))
    Console.WriteLine($"mask={row.Key,2} words={row.Count(),4} shortest={Study.Path(row.MinBy(c => c.Cost)!.Test)}");
foreach (var c in selected.Cases)
    Console.WriteLine($"{Study.Path(c.Test)} detects {string.Join(", ", corpus.Faults.Where((_, i) => (c.Mask & (1 << i)) != 0))}");

if (args is ["emit", var path, ..])
{
    var source = Emit.Source(selected, extended);
    using var stream = new StreamWriter(new FileStream(path, FileMode.CreateNew));
    stream.Write(source);
    return;
}
Checks.Run(corpus);
