using System.Collections.Immutable;
using System.Diagnostics;
using Immutive.Optimize;

public readonly record struct Line(int Units, int Shelf);

internal static class Program
{
    static long Total(ImmutableList<Line> lines) => lines.Sum(x => (long)x.Units);

    public static void Main(string[] args)
    {
        var rows = ImmutableList.CreateRange(Enumerable.Repeat(new Line(2, 1), 100_000));
        Show("Initial");
        rows = rows.SetItem(0, rows[0] with { Units = 5 });
        Show("Edit units");
        rows = rows.SetItem(0, rows[0] with { Shelf = 2 });
        Show("Move shelf");
        Show("Repeat");
        rows = rows.SetItem(0, new(7, 1)).RemoveAt(1);
        Show("Two edits");
        if (!args.Contains("--edit")) return;

        Console.WriteLine("Enter a row and a quantity (e.g. 42 10), or press Enter to finish.");
        while (Console.ReadLine() is { Length: > 0 } input)
        {
            if (input.Split(' ', StringSplitOptions.RemoveEmptyEntries) is [var a, var b] &&
                int.TryParse(a, out int row) && row >= 0 && row < rows.Count && int.TryParse(b, out int units))
            {
                rows = rows.SetItem(row, rows[row] with { Units = units });
                Show("Edit");
            }
            else Console.WriteLine($"Use a row from 0 to {rows.Count - 1} and an Int32 quantity.");
        }

        void Show(string change)
        {
            var before = Optimization.Current;
            var start = Stopwatch.GetTimestamp();
            long value = Total(rows);
            var elapsed = Stopwatch.GetElapsedTime(start);
            var after = Optimization.Current;
            string path = after.Scans != before.Scans ? "scan" : after.Hits != before.Hits ? "reuse"
                : after.Updates != before.Updates ? "delta" : "LINQ";
            long reference = rows.AsEnumerable().Sum(x => (long)x.Units);
            if (reference != value) throw new InvalidOperationException("The LINQ result differs.");
            Console.WriteLine($"{change,-12} {value,8}  {path,-5}  {elapsed.TotalMicroseconds,9:F1} us");
        }
    }
}
