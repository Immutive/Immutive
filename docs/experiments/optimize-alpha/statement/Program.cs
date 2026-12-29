using System.Globalization;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
var daily = new Dictionary<(DateTime Day, string Desk), (int Fills, decimal Turnover)>();

// This feed contains four unquoted fields. The two venues use different reference separators.
foreach (var line in File.ReadLines(args[0]).Skip(1))
{
    var fields = line.Split(',');
    if (fields.Length != 4 ||
        !DateTime.TryParseExact(fields[0], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ||
        !int.TryParse(fields[1], NumberStyles.None, CultureInfo.InvariantCulture, out int quantity))
        throw new InvalidDataException(line);

    decimal price = QuantConnect.Parse.Decimal(fields[2]);
    string desk = TradeReference.Desk(fields[3]);
    var key = (day, desk);
    var prior = daily.GetValueOrDefault(key);
    daily[key] = (prior.Fills + 1, prior.Turnover + price * quantity);
}

Console.WriteLine("date,desk,fills,turnover");
foreach (var row in daily.OrderBy(p => p.Key.Day).ThenBy(p => p.Key.Desk, StringComparer.Ordinal))
    Console.WriteLine($"{row.Key.Day:yyyy-MM-dd},{row.Key.Desk},{row.Value.Fills},{row.Value.Turnover:F2}");

public static class TradeReference
{
    public static string Desk(string s) => string.IsNullOrEmpty(s) ? s : s.Split(new[] { '|', ';' }).FirstOrDefault();
}
