using static Workflows.Import;

namespace WorkflowLab;

internal enum DataError { None, Number, Limit }

internal sealed class DataSession
{
    private Totals totals = Transition.Initial;
    public long Count => totals.Count;
    public long Sum => totals.Sum;
    public long Batches { get; private set; }
    public string Csv => Batches == 0 ? "" : Render(totals);
    public int? ErrorLine { get; private set; }
    public DataError Error { get; private set; }

    // Inspect only the first three values. The complete batch still needs a single decision.
    public static IEnumerable<(string Reading, long Scaled)> Preview(string lines)
    {
        using var reader = new StringReader(lines);
        for (int i = 0; i < 3 && reader.ReadLine() is { } line; i++)
        {
            var step = Transition.Step(Transition.Initial, new(line));
            if (!step.Accepted) yield break;
            yield return (line, step.State.Sum);
        }
    }

    public bool Add(string lines)
    {
        // Match File.ReadLines: a final line terminator does not add an empty row.
        var text = lines.Replace("\r\n", "\n").Replace('\r', '\n');
        if (text.EndsWith('\n')) text = text[..^1];

        var result = Transition.Step(totals, new(text));
        if (!result.Accepted)
        {
            FindError(text);
            return false;
        }

        totals = result.State;
        Batches++;
        ErrorLine = null;
        Error = DataError.None;
        return true;
    }

    // Only a rejected batch needs the slower per-line check. Don't commit a prefix.
    private void FindError(string text)
    {
        var candidate = totals;
        int line = 0;
        foreach (var range in text.AsSpan().Split('\n'))
        {
            line++;
            var row = new Page(text[range]);
            var step = Transition.Step(candidate, row);
            if (!step.Accepted)
            {
                ErrorLine = line;
                Error = Transition.Step(candidate with { Limit = long.MaxValue }, row).Accepted
                    ? DataError.Limit : DataError.Number;
                return;
            }
            candidate = step.State;
        }
    }
}
