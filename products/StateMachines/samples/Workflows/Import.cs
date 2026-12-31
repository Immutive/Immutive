using System.Globalization;
using Immutive.StateMachines;

namespace Workflows;

// Each committed page contributes twice the sum of its readings to the running total.
internal static class Import
{
    internal readonly record struct Totals(long Count, long Sum, long Limit);
    internal readonly record struct Page(string Lines);

    internal static readonly Transition<Totals, Page, Totals> Transition = new(
        new(0, 0, 100_000_000), Transform, totals => totals.Sum >= 0 && totals.Sum <= totals.Limit);

    internal static IEnumerable<Page> Read(string path) =>
        File.ReadLines(path).Chunk(16_384).Select(lines => new Page(string.Join('\n', lines)));

    private static Decision<Totals, Totals> Transform(Totals totals, Page page)
    {
        long count = totals.Count;
        long sum = totals.Sum;
        var text = page.Lines.AsSpan();
        foreach (var range in text.Split('\n'))
        {
            var line = text[range];
            if (line.Length is < 1 or > 10 || line.ContainsAnyExceptInRange('0', '9') ||
                !int.TryParse(line, NumberStyles.None, CultureInfo.InvariantCulture, out int reading))
                return Decision<Totals, Totals>.Reject("Enter one nonnegative 32-bit integer per line.");
            if (count == long.MaxValue || sum > long.MaxValue - 2L * reading)
                return Decision<Totals, Totals>.Reject("Aggregate overflow.");
            sum += 2L * reading;
            count++;
        }
        var next = totals with { Count = count, Sum = sum };
        return Decision<Totals, Totals>.Accept(next, next);
    }

    internal static string Render(Totals totals) =>
        FormattableString.Invariant($"count,scaled_sum\n{totals.Count},{totals.Sum}\n");
}
