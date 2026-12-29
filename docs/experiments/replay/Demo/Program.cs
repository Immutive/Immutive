using System.Globalization;
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

if (args is ["bench"])
{
    Measure.Run();
    return;
}
if (args is ["find", var target, ..])
{
    var candidate = Parse<Lane>(target);
    var inputs = args.Length == 2 ? Study.Inputs : args.Skip(2).Select(Parse<Input>).ToArray();
    var search = Comparison.Compare(Study.Record(Lane.Sync, inputs).Minimize(),
        Study.Record(candidate, inputs).Minimize());
    Console.WriteLine($"{search.Finding} depth={Study.Depth} pairs={search.Pairs}");
    Console.WriteLine($"shortest difference: {Study.Path(search.Difference)}");
    Console.WriteLine($"first one-sided input: {Study.Path(search.Gap)}");
    if (search.Difference is { } word) Study.Replay(candidate, word);
    return;
}
if (args is ["replay", var name, _, ..] && args.Length <= Study.Depth + 2)
{
    Study.Replay(Parse<Lane>(name), args.Skip(2).Select(Parse<Input>).ToArray());
    return;
}
if (args.Length > 0)
    throw new ArgumentException("Use find LANE [INPUT ...], replay LANE INPUT [up to four], or bench.");

Checks.Run();

static T Parse<T>(string value) where T : struct, Enum =>
    Enum.GetNames<T>().Contains(value) ? Enum.Parse<T>(value) : throw new ArgumentException(value);
